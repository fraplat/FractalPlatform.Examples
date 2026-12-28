# How to run and test an application in Sandbox

Which mode to start and when is in [Strategy](#strategy), read it first: it saves most of the time.

Sandbox with `InterfaceType` `None` runs one application without UI and gives a REST service to control it. An agent reads the active form as JSON, raises an event and checks the form which is returned.

The API was checked with TaskTracker, Booking, Helpdesk, InvoiceManager and several small examples. Statements marked with *(not run)* come from reading the code only.

With `InterfaceType` `Web` and `--Api=true` the same service also controls a real browser: screenshots, clicks, problems of the layout, errors and time of the page. See [Browser](#browser).

A deployed application has the same API on the server, see [RemoteApi.md](RemoteApi.md). The server needs the header `DeploymentKey`. Sandbox accepts it, but does not check it, so it can be absent.

How to write an application is in [ProjectGuide.md](ProjectGuide.md), short rules are in [AGENTS.md](../AGENTS.md).

- [Strategy](#strategy)
- [Quick start](#quick-start)
- [How it works](#how-it-works)
- [Endpoints](#endpoints)
- [Answer with a form](#answer-with-a-form)
- [Events](#events)
- [Post data](#post-data)
- [Reading data](#reading-data)
- [AutoTesting scenarios](#autotesting-scenarios)
- [Browser](#browser)
- [Recipes](#recipes)
- [What to check](#what-to-check)
- [Errors and their causes](#errors-and-their-causes)
- [What None mode does not check](#what-none-mode-does-not-check)

## Strategy

**Debug everything in `None`. Start `Web` only for pages with an own layout, when their logic already works.**

| What is checked | Mode |
|-----------------|------|
| Logic, access, validation, statuses, calculated values, saved data | `None` |
| Standard forms, without a file in `Layouts/` | `None`. The platform draws them, there is nothing of the application to check in `Web` |
| Several users at once | `None`, `Web` has one session |
| Slow events and queries | `None`, `/profile` |
| Which dimensions are applied, in which order, which of them is slow | `None`, [`/profile/dimensions` and `/dimensions/order`](#reading-data) |
| Why the code works in a wrong way, what an external service answered | `None`, `/logs` |
| Own layouts: html, styles, a phone | `Web` |
| Links and scripts of a layout | `Web`. `None` clicks an attribute even if the html has no link for it |
| Time of rendering and loading of a page | `Web`, `/browser/profile` |

If the application does not have `Layouts/`, do not start `Web` at all. Exceptions: the user asks how it looks, or an error is seen only in a browser.

Time of the same steps, Helpdesk, December 2026:

| | `None` | `Web` |
|---|--------|-------|
| Start until the API is ready | 1.2 s | 2.5 s |
| Sign in, open a list, open a document, close it, start again | 0.6 s | 0.9 s by `/event`, 1.6 s by real clicks |

Sandbox itself is fast. Most of the time is spent by separate commands of the agent and by extra builds, so save them first.

### Order of work

1. Build the application once and start `None`.
2. Write one script with a whole scenario for each role and run it by one command. Print only what is checked: `ok`, `openForms`, `validationErrors`, needed fields. Do not run a command for each request.
3. Correct all found errors together, then repeat the scenarios which they touch. Do not go to `Web` while there are errors.
4. No own layouts: finish here.
5. Start `Web` once and leave it running. Open each page by `/event`, it is faster than clicks.
6. For each page call `/browser/layout` with the width 1280 and 390 and read `problems` and `errors`. It is text, so it is cheaper than an image. Correct the html, call `POST /browser/reload`, repeat.
7. When `problems` is empty, take one screenshot for each width and look at it: colors, distances and alignment are not in `problems`.
8. Go through the main scenario by real clicks once, to check links and scripts of the layouts.

Do not leave all layouts to the end when there are many of them. Check the first page in `Web` as soon as it is ready, then write others: a mistake in a common header or style is corrected once, not on each page.

Do not repeat in `Web` what was checked in `None`: both use the same forms and events. After a change of C# repeat the scenario in `None` only.

### What to do after a change

| Changed | Action |
|---------|--------|
| Html in `Layouts/` | `POST /browser/reload`. No build, no restart. The same for styles and images in `Files/` *(not run)* |
| Documents and dimensions in `Database/` | `POST /start` with `{"resetDatabase":true}`. No build, no restart |
| C# | `POST /stop`, build the project of the application only, start again |

Stop **every** Sandbox of this application before a build. In `Web` a running one holds the dll: the build waits for more than 10 seconds and fails. In `None` the build works, but the running Sandbox still has the old code.

## Quick start

1. The dll of the application has to be in `Assemblies` of `FractalPlatform.Sandbox/appsettings.json`.
2. Build the application. Sandbox does not build it, it loads `bin/Debug/net11.0/FractalPlatform.<App>.dll`.
3. Start Sandbox **in the background**: the process works until `POST /stop` or Ctrl+C.

```bash
dotnet build FractalPlatform.Sandbox
dotnet build Projects/FractalPlatform.TaskTracker
FractalPlatform.Sandbox/bin/Debug/net11.0-windows7.0/FractalPlatform.Sandbox.exe --AppName=TaskTracker --InterfaceType=None
```

Sandbox is built only once, until its own code or `appsettings.json` is changed. `dotnet run --project FractalPlatform.Sandbox -- ...` also works, but it checks the build each time: 4 seconds instead of 1.

Arguments replace values of `appsettings.json` for this run only, so do not edit that file for a test: `--AppName=`, `--InterfaceType=`, `--BaseUrl=` (the server for [scenarios](#autotesting-scenarios)), `--UrlTag=` (the part of the address after `?tag=`).

Wait for this line, the address is in it. The port is the first free one from 8123, so do not hardcode it. Several Sandboxes can work at the same time, each has its own port and its own copy of the database:

```
API of TaskTracker application is ready on http://127.0.0.1:8123, GET / shows help. Press Ctrl+C to stop.
```

If the process ends instead, the reason is in the output after `Error:`.

```bash
U=http://127.0.0.1:8123
post() { curl -s -H "Content-Type: application/json" -d "$2" "$U$1"; }

curl -s $U/form
post /event '{"event":"click","control":"NewTask"}'
post /event '{"event":"save","values":{"Title":"First task","Priority":"High"}}'
post /stop '{}'
```

The same as one command, from the start to the stop. Print less for a long scenario:

```bash
S=FractalPlatform.Sandbox/bin/Debug/net11.0-windows7.0/FractalPlatform.Sandbox.exe
LOG=$(mktemp)
$S --AppName=TaskTracker --InterfaceType=None > $LOG 2>&1 &
for i in $(seq 100); do grep -q "is ready on\|Error" $LOG && break; sleep 0.1; done
U=$(grep "is ready on" $LOG | grep -o "http://127.0.0.1:[0-9]*")
[ -z "$U" ] && cat $LOG
post() { echo "> $2"; curl -s -m 30 -H "Content-Type: application/json" -d "$2" "$U$1" | grep -E '"(ok|message|code)"|^  "openForms"' -A1; }

post /event '{"event":"click","control":"NewTask"}'
post /event '{"event":"save","values":{"Title":""}}'
post /stop '{}'
```

Do not call `wait` without a number of a process in such a script: it waits for Sandbox too, which works until `/stop`.

In PowerShell:

```powershell
Invoke-RestMethod http://127.0.0.1:8123/event -Method Post -ContentType application/json -Body '{"event":"click","control":"NewTask"}' | ConvertTo-Json -Depth 20
```

What to do after a change of code, data or layouts is in [Strategy](#what-to-do-after-a-change).

## How it works

- `DOMForm` is a form with controls in memory. WinForms and html pages are drawn from it. In `None` mode nothing is drawn, the API works with `DOMForm` directly.
- Events go through the same code as clicks in a browser. Validation, Security, Enum, Computed and `OnEventDimension` work as in the real interface.
- Forms are a stack. An event is raised on the active form, the top one. `save` and `cancel` close it, the form below becomes active.
- A user session is one user with a stack of opened forms, like a window of a browser. Sandbox starts with the session `main`, others are opened by `POST /start` with a name, see [several users](#several-users). All sessions work with one database.
- **The database is a temporary copy**, documents of the project are never changed. It is deleted when Sandbox stops.
- **Files are not copied.** An uploaded file is written to the `Files` folder of the project. Delete it after the test.
- **External services are real.** `REST` calls of the application, for example a payment or an SMS, are sent. Leave their keys empty in `Config`.
- There is no authorization, so the service listens on `127.0.0.1` only.

## Endpoints

| Request | What it does |
|---------|--------------|
| `GET /` | Short help as JSON |
| `POST /start` | Opens the application as a new guest. All fields are optional: `tag` - the part after `?tag=`, `now` - date for `GetNowDate()`, `resetDatabase` - `true` takes a fresh copy of the database and closes all other sessions, otherwise data of the previous steps stay, `session` - name of the session, `main` by default. An opened session with this name is replaced |
| `GET /form` | The active form. `?form=Name` - another opened form, `?hidden=true` - also controls which the user can not see |
| `POST /event` | Raises an event, returns the form which is active after it |
| `GET /html` | Html of the active form as the server renders it. `?form=Name` - another opened form |
| `GET /document` | JSON documents of the collection which is the source of the form. `?form=Name` |
| `GET /dimensions` | All dimensions of this collection. `?form=Name`, `?type=Validation` returns one |
| `GET /database` | Stored data: all collections. `?collection=Tickets` returns saved documents of one collection, `&docID=1` one document, `&skip=100&take=100` a part of a big collection |
| `GET /sessions` | All user sessions with their stacks of forms. `?session=olga` returns one, `?documents=false` is a short answer without documents. `?visitors=true` - only on a server, see [RemoteApi.md](RemoteApi.md#real-users) |
| `GET /profile` | Events of the application which were called by the last `POST` of the session: order, time, parameters, results. `?event=OnComputedDimension` returns one event, `?calls=true` adds calls of methods, `?number=12` returns another action from the history |
| `GET /profile/history` | The last 20 actions of all sessions, total time of events and methods |
| `POST /profile/visitors` | Only on a server, see [RemoteApi.md](RemoteApi.md#real-users). Sandbox answers 400 |
| `POST /profile/dimensions` | Turns on profiling of dimensions for next actions: `{}` - the whole database, `{"collections":["Tickets"]}` - these collections, `{"enabled":false}` - off |
| `GET /profile/dimensions` | Dimensions which were called by the last `POST` of the session: order, number of calls, time, who stopped the chain. `?minMs=5` hides short calls |
| `GET /dimensions/order` | Order of dimensions for each operation of the storage: `?collection=Tickets`, `&operation=Update2`. Nothing is executed |
| `GET /logs` | Messages of `Log(...)`, requests and answers of `REST`, validation errors, for all actions since the start. `?after=12`, `?text=REST`, `?session=olga`, `?take=100`, `?full=true` |
| `GET /search` | Finds a text in code, documents, layouts and files of the project: `?text=Status` |
| `GET /context` | User, roles, URL tag, date, opened forms |
| `POST /deploy` | Only on a server, see [RemoteApi.md](RemoteApi.md). Sandbox answers 400 |
| `/scenario` | Records an AutoTesting scenario and publishes it, see [AutoTesting scenarios](#autotesting-scenarios) |
| `POST /stop` | Stops the process |

To work with another session add `"session":"olga"` to the body of `POST /event`, and `?session=olga` to `/form`, `/html`, `/document`, `/dimensions`, `/database`, `/profile`, `/profile/dimensions`, `/dimensions/order` and `/context`. Without it the session `main` is used, only `/logs` returns messages of all sessions.

`POST` needs the header `Content-Type: application/json`. The body can be `{}`.

| Status | Meaning | What to do |
|--------|---------|------------|
| 200, `ok: true` | Done | Check the form |
| 200, `ok: false` | The user made a mistake: see `validationErrors`. The form stays opened | Correct the values. It is the expected result of a negative test |
| 400 | The request is wrong, nothing was executed | Read `error.message`, it lists the right names |
| 500 | The application or the platform threw an error: see `error` | Read the console output of Sandbox for the full text |

A 500 is not always a bug: a write to a read only control also answers this way. `isHandledByApplication` is `true` when `OnError` of the application handled the error.

## Answer with a form

`/start`, `/form` and `/event` return the same structure (shortened):

```json
{
  "ok": true,
  "session": "main",
  "user": "Guest",
  "openForms": [ "TaskTracker", "Tasks" ],
  "form": {
    "name": "Tasks",
    "docID": 1,
    "isList": false,
    "events": [ { "event": "save", "text": "Save" }, { "event": "cancel", "text": "Cancel" } ],
    "controls": [
      { "name": "title", "key": "Title", "type": "TextBox", "value": "", "events": [ "change" ] },
      { "name": "priority", "key": "Priority", "type": "ComboBox", "value": "Medium", "items": [ "Low", "Medium", "High" ], "events": [ "change" ] }
    ]
  }
}
```

| Field | Meaning |
|-------|---------|
| `session` | Name of the user session |
| `openForms` | The stack of forms, the last one is active |
| `form` | `null` when the application closed all forms |
| `form.events` | Events of the form which are available now, `text` is the caption of the button |
| `form.isList` | The form shows a list of documents: one grid `Documents`, `docID` is in its rows |
| `form.parentPath` | The form shows a part of the document, for example one row: `LineItems\[1]` |
| `form.layout` | Html file which draws this form in a browser |
| `form.page`, `form.totalPages` | A step of Wizard (from 1) or a page of a list (from 0). `totalPages` can be `null` for a list |
| `controls[].name` | Unique name on the form |
| `controls[].key` | Name of the attribute in the document |
| `controls[].readOnly` | The user can not change the value |
| `controls[].items` | Allowed values of a ComboBox |
| `controls[].rows` | Rows of a grid with `index` from 0. `menu` of a row has its actions |
| `controls[].parts` | Parts of a component such as RadioButton, each has its own `name` |
| `controls[].captcha` | The answer for a captcha, always `1000` in this mode |
| `controls[].error` | Validation error of this control |

A message box is a form too: its name is `MessageBox`, the text is in the control `message`. `save` is the button OK or Yes, `cancel` is No.

## Events

Body of `POST /event`: `event` and fields of this event. `control` is a `name` or a `key` from the form, letter case is ignored.

Events of the form. Raise one only when it is in `form.events`, `language` and `theme` always work:

| Event | Fields | What it does |
|-------|--------|--------------|
| `save` | `values`, `files` | Writes values and saves the form |
| `update` | `values`, `files` | The button Update *(success not run)* |
| `refresh` | | The button Refresh *(success not run)* |
| `cancel` | | Closes the form |
| `nextPage`, `prevPage` | `values` | Next or previous step of Wizard, page of a list |
| `page` | `value` | Page of a list by its number, the first is 0 |
| `filter` | `value` | Searches in a list, an empty string removes the filter |
| `language`, `theme` | `value` | `EN`, `Dark` |

Events of a control:

| Event | Fields | What it does |
|-------|--------|--------------|
| `click` | `control`, `values` | Click on a button, a link or, on a form with a layout, on any attribute. Calls `OnEventDimension` |
| `click` on a grid | `control`, `index`, `column` | Click on a cell of a row |
| `change` | `control`, `values` | The user changed the control: values are written and the form is recalculated. The document is not saved |
| `menu` | `control`, `action`, `index` for a grid | An item of the context menu, `action` is in `menu` |
| `open` | `control`, `index` | Opens a row of a grid or an item of a component |
| `addRow` | `control` | Adds a row and opens its form |
| `deleteRow` | `control`, `index` | Deletes a row |
| `sort` | `control`, `column` | Sorts a grid. Indexes of rows are different after it |

`form` in the body raises the event on a form which is not active. Forms above it are closed first, like in a browser when the user goes back to an old page. If two opened forms have the same name, the top one is taken.

## Post data

`values` is an object: name of a control and its value. Names which are not on the form are refused with 400, so a mistake in a name is not lost.

- A checkbox is `true` or `false`, a number is a number, a date is a string `2026-01-31`.
- Send only what the user changes. Other controls keep their values.
- On a form with a layout, cells of a grid can be sent by full names: `"lines_0__count": 5` *(not run)*. On a form without a layout open the row and change it there.
- A part of a component is sent by its name from `parts`. An event is raised on the part, not on the component:

```json
{"event":"change","control":"example_control_option2","values":{"example_control_option1":false,"example_control_option2":true}}
```

A file goes to a control of the type `UploadFile`:

```json
{"event":"save","values":{"Title":"Cat"},"files":[{"control":"Photo","name":"cat.png","contentType":"image/png","base64":"iVBORw0KGgo="}]}
```

## Reading data

`/form` shows what the user sees. Other requests show where it comes from. They do not change anything.

They give the same information as the tabs of the right bottom panel of FractalStudio:

| Tab | Request |
|-----|---------|
| Json | `/document` |
| HTML | `/html` |
| Events | `/profile`, `/profile/history` |
| Logs | `/logs` |
| Debug Calls | `/profile?calls=true` |
| Profiler | `/profile/dimensions` |
| Database | `/database` |
| Sessions | `/sessions`, on a server with `?visitors=true` |
| Context | `/context`, times of events and methods are in `/profile/history` |
| Search | `/search?text=` |
| AI Chat | No request, it only keeps messages which were typed there |

**`/html`** returns `form`, `layout` (`null` for a standard form) and `html`. It is the form without the standard page around it, before scripts of the page work. It works in `None` too, so `@Name` which is not replaced can be found without a browser. For the result after scripts use [Browser](#browser).

**`/document`** returns the document which the form shows, with attributes hidden from the user:

```json
{ "form": "Bookings", "collection": "Bookings", "documents": [ { "docID": 3, "document": { "Status": "Paid", "DepositPaid": true, "Deposit": 10 } } ] }
```

It is the collection of the form in memory. For a page built with `ToCollection` it is the page object, not a stored document. After `change` it has values which are not saved yet. To check what is saved, use `/database`. Documents of a list are returned in full, also those which are hidden by its filter.

**`/database`** returns what is stored in the database of Sandbox (the temporary copy). It works without opened forms and for any user:

```json
{ "database": "Database", "collections": [ { "name": "Tickets", "documents": 3, "dimensions": [ "UI", "Security", "Validation" ] } ] }
```

`/database?collection=Tickets&docID=3`:

```json
{ "collection": "Tickets", "total": 3, "documents": [ { "docID": 3, "document": { "Subject": "Delivery address", "Status": "New" } } ] }
```

- Security, a filter and a page of the opened list do not hide anything here, so passwords of demo users are visible too.
- Values are as they are stored: Computed values which are not saved and values which are not saved yet are absent.
- Without `take` it returns 100 documents, `total` is the number of all documents.
- It only reads. Change data by events of the application, or take a fresh copy with `resetDatabase`.

**`/sessions`** shows what all users have opened now. Each form of the stack is its collection, the last form is active:

```json
{
  "total": 2,
  "sessions": [
    { "session": "main", "user": "Guest", "roles": [], "activeForm": "Login", "forms": [ { "name": "Login", "docID": 1, "isList": false, "collection": "Login", "documents": [] } ] },
    {
      "session": "ivan", "user": "Ivan", "roles": [ "Agent" ], "activeForm": "Tickets",
      "createdOn": "2026-12-25T20:07:10", "lastAccessTime": "2026-12-25T20:07:11",
      "forms": [
        { "name": "Dashboard", "docID": 1, "isList": false, "collection": "Dashboard", "documents": [] },
        { "name": "Tickets", "docID": 1, "isList": false, "collection": "Tickets", "documents": [ { "docID": 1, "document": { "Status": "InProgress" } } ] }
      ]
    }
  ]
}
```

The example is shortened. `documents` are the same as in `/document?form=Name`: values in memory, with changes which are not saved yet. Forms are not refreshed by this request, so they are as the users see them now. `filter` and `parentPath` are added when the form has them. `unsavedChanges` has `insert`, `update` and `delete`: what the user changed on the form and did not save.

**`/dimensions`** returns settings which are active for the form, together with those added from C# by `ExtendUIDimension` and similar methods:

```json
{ "form": "Tickets", "collection": "Tickets", "dimensions": { "Security": { "Status": { "Formula": "CanMoveStatus" } } } }
```

Use it when a control is hidden, read only or refuses a value and it is not clear why.

**`/profile`** shows what the last `POST /start` or `POST /event` of the session called in the application. It is the same data as the tabs Events and Debug Calls of FractalStudio:

```json
{
  "action": "save",
  "ms": 125.02,
  "summary": [
    { "event": "Handle result", "count": 1, "selfMs": 90.03, "maxMs": 96.61 },
    { "event": "OnComputedDimension", "count": 4, "selfMs": 6.42, "maxMs": 3.3 }
  ],
  "events": [
    {
      "event": "Handle result", "ms": 96.61, "info": { "Result": true, "Collection": "Login", "DocID": 1 },
      "inside": [
        { "method": "DocsWhere", "params": "Users,{'Name':'Olga','Password':'demo-olga'}" },
        {
          "event": "OnComputedDimension", "ms": 3.3, "info": { "CollectionName": "Dashboard", "AttrPath": "New", "Variable": "CountStatus" }, "result": 1,
          "inside": [ { "method": "DocsWhere", "params": "Tickets,{'Status':'New'}" } ]
        }
      ]
    }
  ]
}
```

- `ms` of an event includes everything `inside` of it, `selfMs` does not include events inside. `ms` of the action includes also the work of the platform and creation of the answer.
- `summary` is sorted by `selfMs`: look there first when an action is slow. A big `count` of `OnSecurityDimension` or `OnComputedDimension` with a query inside is a usual cause for a list.
- `Handle result` is the lambda passed to `OpenForm`. Events are recorded also when the application does not override them.
- `isInterrupted` means that the event did not finish, usually because of an error in it or in an event inside. `OnError`, called after the error, is then shown inside of the interrupted event.
- `?calls=true` adds `calls`: a flat list of methods (`DocsWhere`, `.Select`, `.OpenForm`, `MessageBox`) and overridden events with `ms`, `args` and `result`. Long texts and lists are cut. A method called inside of another method is not in the list.
- The first action after the start of the process is slower, code is compiled then. Repeat the action before comparing times.
- Every `POST` which was executed replaces the profile. Requests with the status 400 and `GET` requests do not change it. Events of timers are not in it, they are in `/profile/history`.
- Parameters contain values of forms, passwords of demo users too.

**`/profile/history`** shows the last 20 actions, so an earlier one can be read after the whole scenario by `/profile?number=12`:

```json
{
  "actions": [
    { "number": 11, "time": "2026-12-28T18:52:30", "session": "main", "action": "click Tickets", "ms": 41.5, "events": 12 },
    { "number": 12, "time": "2026-12-28T18:52:41", "session": null, "action": null, "ms": null, "events": 2 }
  ],
  "events": [ { "name": "OnComputedDimension", "count": 8, "totalMs": 9.1, "avgMs": 1.14, "maxMs": 3.3 } ],
  "methods": [ { "name": "DocsWhere", "count": 5, "totalMs": 6.2, "avgMs": 1.24, "maxMs": 2.8 } ]
}
```

- `action` is `null` for events between actions, for example of a timer. They are collected when the next action or this request starts.
- `events` and `methods` are totals of all shown actions. Time includes everything inside, so totals of nested events overlap.
- `resetDatabase` clears the history, together with other sessions.

**`/profile/dimensions`** shows which dimensions the last action called: order, number of calls and time. `/profile` answers what the code of the application did, this request answers what the platform did around it. It is turned off by default. Use it when:

- a value is refused, hidden, changed or sorted, and `/dimensions` does not explain which dimension did it;
- `/profile` shows that an action is slow, but its events are fast.

```bash
post /profile/dimensions '{"collections":["Tickets"]}'   # {} - the whole database
post /event '{"event":"click","control":"Tickets"}'
curl -s "$U/profile/dimensions?minMs=1"
post /profile/dimensions '{"enabled":false}'
```

```json
{
  "enabled": true, "collections": [ "Tickets" ], "action": "click Tickets",
  "summary": [
    { "dimension": "Tickets.Sort", "count": 16, "selfMs": 40.39 },
    { "dimension": "Tickets.Default", "count": 20, "selfMs": 7.06 }
  ],
  "calls": [
    {
      "call": "click Tickets", "count": 1, "ms": 90.66, "selfMs": 10.26,
      "inside": [
        { "dimension": "Tickets.Security.OnScanKeysAndValues2Before", "count": 1, "ms": 0.19, "selfMs": 0.19 },
        { "dimension": "Tickets.Default.OnScanKeysAndValues2Before", "count": 1, "ms": 10.22, "selfMs": 6.73, "stopped": 1 }
      ]
    }
  ]
}
```

- Start with one collection, it is the shortest answer. Turn on the whole database when it is not clear which collection is slow. The setting works for all sessions and stays after `/start` until it is turned off, only next actions are profiled.
- `summary` is sorted by `selfMs`: look there first when an action is slow. A big `count` with a small time of one call means too many reads, usually a query inside of `OnComputedDimension` or `OnSecurityDimension`.
- `dimension` is `Collection.Dimension.Method`. `Tickets/UI.Enum` is the dimension `Enum` of the settings of `UI`. `call` is an event or a method of the application, it is shown only when dimensions were called inside of it.
- Same calls with the same parent are one line with `count`, so the answer does not grow with the number of documents. Lines are in the order of the **first** call, they do not show how repeated calls alternate.
- `ms` includes everything `inside`, `selfMs` does not. Reading and writing of the storage itself, and dimensions of collections which are not chosen, are in `selfMs` of the parent.
- `stopped` is how many times the dimension ended the chain: it returned its own result, refused the operation or threw an error. After it the next dimensions and the storage are not called, only methods `After`, and they are shown `inside` of it.
- `?minMs=5` hides short calls. Do not use it when you look for the order.
- Work in other threads, for example timers, is not in the answer.

**`/dimensions/order`** returns the order of dimensions for each operation by the settings of a collection. Nothing is executed and profiling does not have to be turned on:

```json
{
  "collection": "Tickets",
  "form": { "Update2": "Enum.Before > Security.Before > Validation.Before > StateMachine.Before > Patch.Before > Undo.Before > Document" },
  "database": { "Update2": "Enum.Before > Security.Before > Validation.Before > StateMachine.Before > Document" }
}
```

- `Document` is the operation of the storage itself. Dimensions before it can change or refuse a value, dimensions after it see the result. In the example Validation does not see a value which Security refused.
- `form` is the copy of documents in the opened form, `null` when no form of this collection is opened. `Patch` keeps its changes until they are saved. `database` is the stored collection. Some dimensions work on one side only.
- Names of operations: `Insert2`, `Update2`, `Delete2` change a value, `GetValueByKey2` reads one value, `ScanKeysAndValues2` reads documents, `HasPartKey2` checks if an attribute exists, `BeginUpdate2` and `EndUpdate2` surround changes of a document. The same names with `1` work with indexes. `&operation=Update2` returns one operation, without it only operations with dimensions are returned.
- The order is defined by the platform, it can not be changed in the application.

**`/logs`** returns messages which were written since the start of the process, the same as the tab Logs of FractalStudio:

```json
{
  "total": 2, "last": 5,
  "logs": [
    { "number": 4, "time": "2026-12-25T20:48:17", "session": "ivan", "action": "save", "message": "ValidationError: 'Name' attribute is required." },
    { "number": 5, "time": "2026-12-25T20:48:18", "session": "main", "action": "click Tickets", "message": "click Tickets by Olga" }
  ]
}
```

The application writes them in C#. `Log` returns `true`, so it can be a part of an expression:

```csharp
Log("Status {0} => {1}", oldStatus, newStatus);
```

The platform adds requests and answers of `REST`, Sandbox adds validation errors. Errors of the application are not here, they are in the answer of the action and in the console of Sandbox.

- Run the whole scenario first, then read all messages by one request: `action` shows which step wrote each of them. To read only new ones pass `last` of the previous answer: `/logs?after=5`.
- `session` and `action` are `null` for messages between actions: timers and pages which were opened not by the API. `time` is the end of the action, not of the message.
- A message is cut to 500 characters, `?full=true` returns all of it. `?text=` finds a part of a message. `total` is the number of found messages, without `take` the last 100 of them are returned. 1000 last messages are kept.
- `/start` and `resetDatabase` do not clear them.
- Addresses and answers of `REST` can contain keys and personal data. Do not copy them to a report.
- `Log` needs a build. To see values without a change of code look at `/profile?calls=true` first. Delete temporary `Log` calls after debugging.

**`/search`** finds a text without letter case, for example where an attribute is used:

```json
{ "text": "NewTask", "total": 1, "files": [ { "section": "Code", "path": "TaskTrackerApplication.cs", "matches": 3, "lines": [ { "line": 46, "text": "case \"NewTask\":" } ] } ] }
```

`section` is `Code`, `Database`, `Layouts` or `Files`. It reads `.cs`, `.html`, `.css`, `.js` and `.json` files of the project, not the temporary database: changed documents are in `/database`. The first 5 lines of a file and the first 100 files are shown, `matches` and `total` count all.

**`/context`** returns the user with roles, language and theme, `urlTag`, `now`, opened forms and other values of `Context`. Some of them are printed on forms, for example the name of the user.

## AutoTesting scenarios

A scenario is a recorded session of a user which FractalPortal replays and compares page by page. Sandbox records it with the same code as the platform, then sends it to a server, where it is shown in FractalPortal -> Testing -> Scenarios. In Sandbox it works only with `--InterfaceType=None`. The API of a server records scenarios too, see [RemoteApi.md](RemoteApi.md#autotesting-scenarios).

| Request | What it does |
|---------|--------------|
| `POST /scenario/start` | Opens the application on a fresh database and starts the recording. `name` is required and unique on the server. Optional: `description`, `tag`, `now`, `checkResult` (`AttrsAndValuesTheSame` by default, `None`, `NoExceptions`, `PageNameTheSame`, `CountAttrsTheSame`, `AttrsTheSame`), `runEvery` (`Never` by default, `Day`, `Week`, `Month`) |
| `GET /scenario` | Recorded steps |
| `POST /scenario/stop` | Finishes the recording |
| `POST /scenario/cancel` | Forgets the scenario |
| `POST /scenario/publish` | Sends the stopped scenario to the server. After an error it can be sent again |

```bash
post /scenario/start '{"name":"TaskTracker - New task"}'
post /event '{"event":"click","control":"NewTask"}'
post /event '{"event":"save","values":{"Title":"First task","Priority":"High"}}'
post /scenario/stop '{}'
post /scenario/publish '{}'
```

- Debug the steps with `POST /start` first, record them when they work. A scenario stores what the application did, its errors too.
- **The scenario has its own database**: a snapshot of `Database/` of the project at `/scenario/start`. The server restores it before each run of this scenario, other scenarios are not affected.
- The server is `BaseUrl` of `appsettings.json`, `--BaseUrl=` replaces it for one run. `DeploymentKey` is needed as for a deployment.
- **An application which is not on the server is deployed first**: its code, database, layouts and files. For it `FractalPlatform.Deployment` has to be built. An application which is there is not changed, so if its code is older than the local one, the scenario can fail: ask the user to deploy it.
- `publish` does not run the scenario. **A run replaces the database of the application on that server** with the database of the scenario. Run it on a local platform, not on a server with real data.
- Only the session `main` is recorded.
- A file uploaded during the recording is not saved, only its name gets into the scenario.

## Browser

When to use it is in [Strategy](#strategy).

```bash
FractalPlatform.Sandbox/bin/Debug/net11.0-windows7.0/FractalPlatform.Sandbox.exe --AppName=Booking --InterfaceType=Web --Api=true
```

Two addresses are used: pages are on the first free port, the API is on the next one. Take the address from the line `API of Booking application is ready on ...`. The window is outside of the screen, `--ShowWindow=true` shows it. The database is a temporary copy, as in `None`. Without `--Api=true` the `Web` mode has no API and works with the database of the project.

It is WebView2, the engine of Edge. Nothing has to be installed, but it works in Windows only and does not show how Safari or Firefox draw the page.

| Request | What it does |
|---------|--------------|
| `GET /browser/screenshot` | PNG of the screen. `?width=390&height=844` - another size for this image, `?full=true` - the whole page, `?selector=%23frm` - one element |
| `GET /browser/layout` | Problems of the layout and elements which a user can click, with selectors and positions. `?width=390`, `?texts=true` - also texts with fonts and colors |
| `POST /browser/click` | A real click: `{"text":"Save"}` or `{"selector":"#btnSave"}`. `"count":2` - double click, `"button":"right"` - context menu |
| `POST /browser/type` | `{"selector":"[name=title]","value":"First task"}` replaces the value, also chooses an item of a list or a date. `"key":"Enter"` presses it after the text |
| `POST /browser/reload` | Opens the page of the active form again, after a change of its layout |
| `POST /browser/size` | Screen for next requests: `{"width":390,"height":844}`. `{}` returns 1280x800 |
| `GET /browser/errors` | Errors since the last action |
| `GET /browser/profile` | Time of the last action |

A width less than 768 is a phone: the page is shown by its `<meta name="viewport">`.

```bash
curl -s "$U/browser/screenshot?width=390&full=true" -o page.png
post /browser/click '{"text":"Book a visit"}'
post /browser/type '{"selector":"select[name=service]","value":"Haircut"}'
```

An action waits until the new page is loaded and returns the active form like `/event`, with one more property:

```json
"browser": { "action": "click Book a visit", "ms": 371.5, "isNewPage": true, "url": "http://127.0.0.1:8123/Booking/NewBooking/?ns=0&page=1", "errors": [] }
```

- `text` is the caption of an element, letter case is ignored. If several elements have it, the answer is 400 with their selectors.
- An element which is hidden, disabled or covered by another one is refused with 400: a user can not click it either.
- After `type` the control loses focus, so its event `change` is raised. With `key` it does not.
- `dialogs` has texts of `alert` and `confirm`, they are always accepted. `newWindows` has addresses of links with `target="_blank"`, they are not opened.
- `ok` is `false` when the form has validation errors or the application threw an error.

`/form`, `/document`, `/database`, `/profile`, `/context`, `/sessions` and `/dimensions` work with the same user session. `POST /event` raises the event without a click and then opens the active form in the browser: sign in this way, then look at pages. A page which is opened again does not show validation errors, use a click to see them. Upload a file by `/event` too. There is only one user session in this mode, `main`.

### Problems of the layout

`problems` of `/browser/layout`, not more than 10 of each type:

| Type | Meaning |
|------|---------|
| `outside`, `horizontalScroll` | An element or the page is wider than the screen |
| `covered` | A user can not click the element, `message` says what is above it |
| `cutText` | Text does not fit into a block with `overflow: hidden` |
| `brokenImage` | An image is not loaded |
| `token` | `@Name` is on the page instead of a value |
| `noViewport` | No `<meta name="viewport">`, a phone shows a small copy of the desktop page |
| `empty` | There is nothing on the page |

An empty list does not mean that the page looks good: colors, alignment and distances are seen only on a screenshot. Check at least 1280 and 390. Standard forms without a layout are made for a desktop and are wide on a phone.

The check scrolls the page and returns it back, so scripts of `onscroll` are called.

### Errors of the page

`source` is `application` (the server threw an error and shows its text instead of the page), `script`, `console` (`console.error`), `network` (a status 400 and more, or no answer) or another source of Chromium. A wrong name in a layout is an `application` error: the platform does not render such a page.

### Time of the page

```json
{
  "action": "click Book a visit", "ms": 371.5,
  "server": { "ms": 89.3, "renderMs": 18.8, "events": [ { "event": "OnEventDimension", "count": 1, "selfMs": 32.08, "maxMs": 47.26 } ] },
  "page": { "serverMs": 20.3, "firstPaintMs": 210, "domReadyMs": 147.4, "loadMs": 149.1, "htmlBytes": 4846, "elements": 43 },
  "browser": { "scriptMs": 0.1, "styleMs": 2.0, "layoutMs": 2.7, "layoutCount": 2, "totalMs": 27.3, "memoryMb": 1.2 },
  "requests": [ { "url": "http://127.0.0.1:8123/Booking/NewBooking/?ns=0&page=1", "method": "GET", "status": 200, "ms": 25.1, "bytes": 5030 } ]
}
```

- `server` is the work of the application for all requests of the action: `renderMs` is creation of html, `events` is the summary of `/profile`, which has all details.
- `page` is counted from the opening of the last page, `null` when the action did not open one. Its `serverMs` is the answer to the last request only.
- `browser` is the work of Chromium: scripts, styles, positions of elements.
- `ms` of the action includes up to 150 ms of waiting for a page which can be opened by a script, so an action without a new page is never faster. Compare the parts, not this number.
- The first action after the start is slower. Repeat it before comparing.
- Events of timers can get to this profile.

## Recipes

### Sign in

The first form is `Login` or a dashboard with the button `Login`. Names and passwords of demo users are in `Database/Users/Document`.

```json
{"event":"save","values":{"Name":"Olga","Password":"demo-olga"}}
```

Check `user` in the answer and `roles` in `/context`. To change the user call `POST /start` with `{}`: data stay, the user is a guest again.

### Open and change a document

```json
{"event":"click","control":"Tickets"}
{"event":"filter","value":"Cannot sign in"}
{"event":"open","control":"Documents","index":0}
{"event":"save","values":{"Status":"Resolved"}}
```

Take `index` from the last answer: a filter, a sort or another page changes it. An application can open the document at once when the list has only one, so look at `isList` before `open`.

### Wizard

```json
{"event":"nextPage","values":{"Service":"Haircut","Barber":"Marco"}}
{"event":"nextPage","values":{"Date":"2027-01-07"}}
{"event":"save","values":{"Name":"Test","Phone":"+380501112233"}}
```

Only controls of the current step are on the form. `save` appears in `events` on the last step.

### Several users

Open a session for every user, they work at the same time on one database:

```json
POST /start {"session":"olga"}
POST /event {"session":"olga","event":"save","values":{"Name":"Olga","Password":"demo-olga"}}
POST /start {"session":"ivan"}
POST /event {"session":"ivan","event":"save","values":{"Name":"Ivan","Password":"demo-ivan"}}
GET  /sessions?documents=false
```

- Check that a filter, an opened document and rights of one user do not change forms of another one.
- An opened list does not read changes of other users by itself. Close it and open it again, as a user does.
- A session lives until `resetDatabase` or the end of the process, also when all its forms are closed.
- `now` is set for one session only.

### Date

```json
{"now":"2030-01-01T10:00:00","resetDatabase":true}
```

`POST /start` with `now` changes `GetNowDate()` of the application, `DateTime.Now` in its code is not changed. It uses the auto testing mode of the platform, where auto login after a registration works in another way. Do not send `now` in a test of registration.

### Page by a link

`POST /start` with `{"tag":"Confirm-abc"}` opens the application as `?tag=Confirm-abc` does.

## What to check

Start each scenario with `{"resetDatabase":true}`, then scenarios do not depend on each other.

- [ ] Every button of every form opens what it should, no answer has the status 500.
- [ ] A new document is saved: it is in the list and in `/database` with right values, in the right collection.
- [ ] Every Validation refuses a wrong value: `ok` is `false`, the text of the error is clear.
- [ ] Text with `<` and `"` is refused.
- [ ] Every role: what is on the form and what is not. An event on a hidden or read only control is refused.
- [ ] A user can not open a document of another user. Check it with two sessions.
- [ ] Every status has only allowed next statuses in `items`.
- [ ] Calculated values are right after `save`.
- [ ] Slow actions: `/profile` does not have an event which is called too many times or makes the same query again. If its events are fast, look at `/profile/dimensions`.
- [ ] Yes and No of every confirmation. After a deletion the document is not in `/database`, and documents which refer to it are consistent.
- [ ] Pages by a link: right tag, wrong tag, no tag.
- [ ] Only for own layouts, in `Web`: every page with the width 1280 and 390 has no `problems` and `errors`, its screenshot looks right.

In the report name the scenarios which were run, their results and what was not checked.

## Errors and their causes

| Message | Cause |
|---------|-------|
| `'X' application is not found in assemblies` | The dll is not in `Assemblies` or `AppName` is wrong |
| `X dimension was obfuscated. It is not allowed to run in the sandbox` | `Bin/` was built without this dimension. It was so for `StateMachine` and `Timer` before 2026-12-25. It is not an error of the application: do not delete the dimension, ask the user to update `Bin/` |
| `Control 'X' is not found on the form 'Y'` | Another form is active: compare `openForms`. Or the control is hidden by Security or by `Visible` |
| `ER-1024 'x' control is read only` | Security, `ReadOnly` in UI, or a calculated value |
| `Save button is not visible` and similar | The event is not in `form.events` |
| `ER-1004 X event action not found` | `OnEventDimension` does not have a case for this attribute. In a browser it is an error only if the html has a link for it. The event `change` also needs such a case, without it use `save` with `values` |
| `EnumError: Cannot update ''x'' value` | The value is not in `items` |
| `Application does not have opened forms` | The application closed its last form or `OnStart` failed. `POST /start` returns the error |
| `POST needs the header 'Content-Type: application/json'` | `curl -d` sends another type without `-H` |
| Changes of code are not visible | The application was not built, or Sandbox was not started again |
| `MSB3021`, `MSB3027 Could not copy` in a build | Sandbox with this application is still running in `Web`: `POST /stop`, then build |

## What None mode does not check

- **Html.** Actions do not render files of `Layouts/`. Look for an error in `@Name.Value` in `/html`, check the page and styles in the [browser](#browser).
- **Which attributes are links in a layout.** The API lets you click any attribute of a form with a layout, even if the html has no link for it. A click in the browser needs a real link.
- **Load.** Requests of all sessions are executed one by one, so races of parallel requests are not visible.
- **Messages between applications.** `SendMessage` returns `false` in Sandbox.
- **Deployment.** Forbidden text in `.cs` files (rule 5 of `AGENTS.md`) is checked by the server only.
