# How to deploy and control an application on a server

The server (`FractalPlatform.Client.WebApp`) has the same REST API as Sandbox. An agent deploys an application, reads its forms as JSON, raises events, takes screenshots of real pages.

It is plain HTTP with JSON, no client or MCP library is needed.

Requests, answers, events and recipes are the same, they are described in [Sandbox.md](Sandbox.md). This guide has only what is different on a server. Debug an application in Sandbox first: it is faster and does not touch real data.

- [Rules](#rules)
- [Quick start](#quick-start)
- [Key](#key)
- [Deployment](#deployment)
- [AutoTesting scenarios](#autotesting-scenarios)
- [Differences from Sandbox](#differences-from-sandbox)
- [Browser](#browser)
- [Errors and their causes](#errors-and-their-causes)
- [Settings of the server](#settings-of-the-server)

## Rules

- **Deploy or change data on a server only when the user asked for it** and named the server and the application.
- **The database is real.** Every `save`, `deleteRow` or click changes documents which users see. There is no copy and no undo. Emails, payments and messages are sent.
- **`recreateDatabase=true` deletes all documents of users.** Send it only when the user directly asked to replace the data.
- **A deployment replaces whole parts.** Never send one changed file of `Database/` or `Files/`: the others are deleted, see [Deployment](#deployment).
- **Do not print the key** and do not write it to files of the repository, to an address or to a report.

## Quick start

```bash
U=https://fraplat.com/mars/TaskTracker/AgentApi
H="DeploymentKey: $DEPLOYMENT_KEY"
get()  { curl -s -L -H "$H" "$U$1"; }
post() { curl -s -H "$H" -H "Content-Type: application/json" -d "$2" "$U$1"; }

get /                                      # help with all endpoints
post /start '{}'                           # a new guest
get /form
post /event '{"event":"click","control":"NewTask"}'
get "/browser/screenshot?width=390" > page.png
post /stop '{}'                            # closes sessions of the API, not the application
```

The address is `<server>/<App>/AgentApi/<endpoint>`. When the application has its own domain, it is `https://<app>.<domain>/AgentApi/<endpoint>`.

Always call `POST /stop` at the end: it closes the browser and sessions. They are also closed after 30 minutes without requests (`SessionTimeoutMinutes`).

## Key

Every request, also `GET /`, needs the header `DeploymentKey` with the deployment key of the account which owns the application. It is the same key which `FractalPlatform.Deployment` uses.

- The key is accepted only in the header, not in the address and not in the body.
- Sandbox does not check the key, so the header can be sent there or not. The same script works with both, only the address is different.
- Whoever has the key can read the whole database and act as any user who can sign in. Treat it as a password of an administrator.
- Applications of the platform itself (FractalPortal, FractalStudio, FractalStudioSource, Vibe, VibeTrainer, Movies, Test) are not available.

## Deployment

**Each part of the application is replaced as a whole.** Send all files of the part, not only the changed ones. A part which is not sent is not changed.

| Part | What is lost on the server when a file is not sent |
|------|----------------------------------------------------|
| Sources, `*.cs` in the root of the project | The file, so the build fails |
| `Layouts/` | The layout |
| `Files/` | The file, **also files which users uploaded** |
| `Database/` | A collection which is not sent, **with all documents of users**. The same for its dimensions |

Documents of the users stay only when the first document of their collection (`0000000001.json`) is sent. It is the sample for all others: they get its new attributes, and **attributes which are absent in it are deleted from all documents**. So it must have every attribute which the application saves, also optional ones: `""` for a value, `[]` for an array. Items of an empty array are kept as they are. An attribute of an item is kept when at least one item of this array in the first document has it. `?recreateDatabase=true` replaces documents too.

Before the first change of `Database` or `Files` download a copy: `GET <server>/<App>/DownloadFile?fileType=Database` (`Files`, `Layouts`, `Code`) with the same header returns a zip.

### Files in JSON

`POST /deploy` with `Content-Type: application/json`. No archives and no local files are needed:

```json
{
  "files": [
    { "path": "TaskTrackerApplication.cs", "text": "using FractalPlatform.Client.App; ..." },
    { "path": "Database/Tasks/Document/0000000001.json", "text": "{\"Title\":\"First task\"}" },
    { "path": "Database/Tasks/UI/Document/0000000000.json", "text": "{...}" },
    { "path": "Layouts/Tasks.html", "text": "<div>...</div>" },
    { "path": "Files/logo.png", "base64": "iVBORw0KGgo=" }
  ]
}
```

- Paths are the same as in the project. `.cs` files are allowed only in its root, other files only in `Database/`, `Files/` and `Layouts/`. Do not send `.csproj`, `README.md`, `bin` and `obj`.
- `text` is a string, also for JSON documents. Use `base64` for images and other binary files.
- The server checks the whole request before the deployment. After a wrong path nothing is changed.
- The limit is 64 MB. Send zip files for more.

### Zip files

A multipart form, the name of each file in the form is a part. The content of the folder is in the root of the zip:

| Name | File |
|------|------|
| `Databases` | Zip of `Database/` |
| `Files` | Zip of `Files/` |
| `Layouts` | Zip of `Layouts/` |
| `Sources` | Zip with `.cs` files only |
| `Assembly` | The built `FractalPlatform.<App>.dll` instead of `Sources`. The account needs a permission for it (`IsDirectAssemblyDeploymentAllowed`) |

```bash
curl -s -H "$H" -F "Databases=@database.zip" -F "Sources=@sources.zip" "$U/deploy"
```

`zip -qr` on Linux and macOS or `tar.exe -a -c -f database.zip -C Database .` on Windows makes such files.

### Answer

```json
{ "ok": true, "application": "TaskTracker", "deployed": ["Databases", "Sources"] }
```

- Parts are deployed in the order `Databases`, `Files`, `Layouts`, `Sources`, `Assembly`.
- After an error the rest is not deployed: `deployed` has parts which are already on the server, `error.message` has the reason or the log of the build.
- The application may be new, then it does not need to exist on the server.
- A deployment closes all sessions of the application, also of its users. Call `POST /start` after it.
- Sources are built by a separate service of the server, it takes up to 30 seconds. Rule 5 of [AGENTS.md](../AGENTS.md) is checked here.
- Types used by the built assembly are checked too, also when it is sent as `Assembly`. The error names the type, for example `'System.IO.File' is not allowed`.

### Check after a deployment

1. `POST /start`, then `GET /form`: the expected form is active, `ok` is `true`.
2. `GET /database`: collections and numbers of documents are as before, or as in the project when the database was replaced.
3. `GET /browser/layout?width=1280` and `width=390` for pages with an own layout.
4. `GET /logs` after main actions.
5. `POST /stop`.

Open and read forms. Do not save test documents unless the user agreed; delete them afterwards.

## AutoTesting scenarios

An agent can record a scenario on the server, without Sandbox. Requests are the same as in [Sandbox.md](Sandbox.md#autotesting-scenarios), `post` is from [Quick start](#quick-start):

```bash
post /scenario/start '{"name":"TaskTracker - New task"}'
post /event '{"event":"click","control":"NewTask"}'
post /event '{"event":"save","values":{"Title":"First task"}}'
post /scenario/stop '{}'
post /scenario/publish '{}'
```

`publish` saves the scenario in FractalPortal -> Testing -> Scenarios of the same server and returns its `docID`. After an error it can be sent again. When the name is used (`ER-1306`), cancel the scenario and record it with another name.

- **The recording works with a copy of the real database** taken at `/scenario/start`, so data of users is not changed. The scenario keeps this copy, with data of users too.
- Only the database is copied. Files written by the application, `REST` requests and messages to users are real during the recording.
- `/scenario/start` closes other sessions and the browser of the API. `/browser/*` is refused until `/scenario/stop`. After it the next request opens the application on the real database.
- `/stop`, a deployment and a long pause without requests (`SessionTimeoutMinutes`) can remove a scenario which is not published.
- **A run replaces the real database of the application by the copy of the scenario**: changes made after the recording are lost. The API does not run scenarios, but `runEvery` does it by a schedule. Leave `Never` on a server with real data, unless the user asked for it.

## Real users

The API shows the same as the right bottom panel of FractalStudio, the table of tabs is in [Sandbox.md](Sandbox.md#reading-data). Real users of the application are not shown until they are asked for:

- `GET /sessions?visitors=true` adds `visitors`: user, roles, context, stack of forms with documents and `unsavedChanges`, 20 documents for each form. `&documents=false` is a short answer. Without the parameter only their number is returned, `totalVisitors`. Reading does not change these sessions and does not prolong them. Full identifiers and access tokens are not shown. The system session of the application is in the list too.
- `POST /profile/visitors` with `{}` starts to collect events, methods and logs of real users. Read them in `GET /profile/history`: they are actions with `"action": null`, then `GET /profile?number=12&calls=true`. Messages of `Log` are in `GET /logs` with `"session": null`.
- Turn it off by `{"enabled":false}` as soon as the problem is found: it slows down the application. `/stop` and a long pause without requests turn it off too.
- Values of forms, with passwords and personal data of users, are visible here. Read only what is needed for the task and do not copy it to a report.

`GET /search` reads documents, layouts and files which work on the server now, and the code of the project when the server has it.

## Differences from Sandbox

| | Sandbox | Server |
|---|---------|--------|
| Address | `http://127.0.0.1:8123/form` | `https://<server>/<App>/AgentApi/form` |
| `DeploymentKey` | not checked, can be absent | required |
| Database | a temporary copy | the real one |
| `POST /start` with `resetDatabase` | takes a fresh copy | refused with 400 |
| `/scenario/*` | records on a copy of the database of the project, sends the scenario to `BaseUrl` | records on a copy of the real database, saves the scenario on this server |
| `POST /deploy` | refused with 400: build the project and start Sandbox again | deploys parts of the application |
| `POST /stop` | ends the process | closes sessions and the browser of the API, users do not notice it |
| The session `main` | opened at the start | opened by the first request which needs it |
| Several sessions with the browser | no | yes. The browser always shows `main`, others work without it |
| `GET /logs`, `GET /profile/history` | also what happened between actions | only actions of the API, until `POST /profile/visitors`. Events of other users in the same moment can get there too |
| `GET /search` | files of the project | files which work on the server |
| `filesPath` in `GET /context` | folder | `null` |
| `server.renderMs` in `GET /browser/profile` | time of html | absent, it is a part of `server.ms` |

A password of the application (`AppPasswords` of the project) works as for visitors: the first form asks for it.

An error on a page closes the session of the visitor, it is the same for all users of the server. The next request opens a new guest.

## Browser

`/browser/*` work as described in [Sandbox.md](Sandbox.md#browser). The server starts its own Chrome or Edge without a window by the first such request, it takes about a second.

After the browser is started, `POST /start` and `POST /event` of the session `main` also open the page. Until then they work without it and are faster, so check logic first and pages later.

After `POST /deploy` call `POST /start` or `POST /browser/reload`, otherwise a screenshot shows the previous page.

## Errors and their causes

An error of the API is JSON: `{"ok":false,"error":{"code":"...","message":"..."}}`.

| Status and code | Cause |
|-----------------|-------|
| 401 `Unauthorized` | There is no header `DeploymentKey` |
| 403 `ER-1210` | Wrong key |
| 403 `ER-1206`, `ER-1207` | The application does not belong to a project or an account. The user has to add it in FractalPortal |
| 403 `Forbidden` | An application of the platform, or the address is blocked by the firewall |
| 503 `Busy` | Another request of the application takes too long, repeat later |
| 404 `NotFound` | The application is not deployed, or the API is turned off on this server |
| 404 without JSON | The server has an old version without this API |
| 400 `DeploymentFailed` | A part is refused, the reason is in the message |
| 400 `There is no browser on the server` | Chrome, Edge or Chromium is not installed. All other requests work |
| 429 `TooManyBrowsers` | Browsers of other applications are open. Call `/stop` for them or wait |
| 503 `BrowserClosed` | The browser was closed or failed. Repeat the request |
| `ER-1280`, the answer can be html | The process of an isolated application was stopped. Repeat the request |
| 400, 500 | The same as in [Sandbox.md](Sandbox.md#errors-and-their-causes) |

## Settings of the server

`AgentApi` in `appsettings.json` of `FractalPlatform.Client.WebApp`, for the administrator:

| Setting | Default | Meaning |
|---------|---------|---------|
| `IsEnabled` | `true` | `false` turns the API off, also `POST /deploy`. `UploadFile` works as before |
| `BaseUrl` | empty | Address which the browser of the server opens. Set it when the server can not reach itself by its public address, for example `http://localhost:5000` |
| `BrowserPath` | empty | Path to Chrome, Edge or Chromium. Empty searches usual folders |
| `BrowserArguments` | empty | Additional arguments separated by spaces |
| `MaxBrowsers` | `3` | Browsers which are open at the same time, one for an application |
