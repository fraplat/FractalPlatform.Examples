# How to build an application on Fractal Platform

This guide was written from the source code of the platform and from building five applications. Statements marked with *(not run)* come from reading the code only and were not checked in a running application.

Short rules and a checklist are in [AGENTS.md](../AGENTS.md).

- [How an application works](#how-an-application-works)
- [Files of a project](#files-of-a-project)
- [Data and queries](#data-and-queries)
- [Dimensions](#dimensions)
- [Reserved names](#reserved-names)
- [Layouts](#layouts)
- [Application class](#application-class)
- [Recipes](#recipes)
- [Errors and their causes](#errors-and-their-causes)
- [Running](#running)
- [Reference projects](#reference-projects)

## How an application works

1. The server creates an instance of `<App>Application` for every user session, so private fields keep the state of one user (current filter, opened document).
2. `OnStart` opens the first form. The part of the address after `?tag=` is in `Context.UrlTag`.
3. A form is a document plus dimensions: settings which describe how to show, check and calculate its attributes. `OpenForm` puts a form on top of the stack, saving or cancelling removes it.
4. Without a layout the platform draws the form itself. With `IsRawPage` and `Layout` it renders your html.
5. A click on an attribute calls `OnEventDimension` with the name of the attribute in `info.Action`.

## Files of a project

```
Projects/FractalPlatform.<App>/
  FractalPlatform.<App>.csproj      copy from FractalPlatform.RealWorld
  .gitignore                        copy from FractalPlatform.RealWorld
  <App>Application.cs
  README.md
  Database/
    <Collection>/
      Document/0000000001.json      documents, from 1
      UI/Document/0000000000.json   dimension, always 0
      Validation/Document/0000000000.json
  Layouts/
    Header.html, Footer.html        shared parts
    <Screen>.html
```

References in the csproj point to `..\..\Bin\*.dll`, so a project works only inside `Projects/`.

Kinds of collections:

| Kind | Example | Purpose |
|------|---------|---------|
| Entity | `Tickets` | stored data |
| Form template | `NewTicket` | one empty document with its own dimensions, a source for `CreateNewDocFor` |
| Page | `Dashboard` | one document for a page, values are filled in C# |
| Settings | `Config` | one document with settings of the application |

## Data and queries

Queries are JSON with single quotes, `$` marks the value to read, `@Name` is a parameter. Parameters are matched by order.

```csharp
// read
var role = DocsWhere("Users", "{'Name':@Name}", name).Value("{'Role':$}");
var names = DocsOf("Clients").Values("{'Name':$}");
var ticket = DocsWhere("Tickets", ticketID).SelectOne<Ticket>();
var ticketIDs = DocsOf("Tickets").GetDocIDs();
var hasClients = DocsOf("Clients").Any();

// write
var docID = AddDoc("Clients", new { Name = name, Phone = phone }.ToJson());
DocsWhere("Tickets", ticketID).Update("{'Status':@Status}", "Closed");
DelDoc("Clients", docID);

// array inside of a document
DocsWhere("Tickets", ticketID).Update("{'Messages':[Add,{'Author':@Author,'Text':@Text}]}", author, text);
DocsWhere("Tickets", ticketID).Delete("{'Messages':[$]}");
```

Things to know:

- **Free text goes last.** Parameters are replaced one by one, so a text which contains `@Status` could be changed by the next parameter.
- **No parameter name may start with another one.** In a query with `@To` and `@ToDate` the first replacement breaks the second name.
- `@Now`, `@UserName`, `@UserAvatar` and `@NewGuid` are filled by the platform and do not need a value.
- `GetNowDate()` gives the current date of the application, it can be replaced in tests. Prefer it to `DateTime.Now`.
- **Read numbers and dates as strings** in classes for `SelectOne` and parse them with the invariant culture. A value typed in a form can be stored as a string, a value from JSON as a number.
- A date can come back as `2026-12-25T00:00:00`, a time like `09:00` can come back with a date. Parse with `DateTime.TryParse` and use `.Date` or `.TimeOfDay`.
- To list documents together with their IDs take `GetDocIDs()` and then `SelectOne` for every ID.
- Documents refer to each other by name in the reference projects. When a name is changed, update the documents which refer to it.

## Dimensions

The ones used most:

| Dimension | JSON | Notes |
|-----------|------|-------|
| UI | `{"Layout":"TicketForm","IsRawPage":true,"Status":{"Visible":false}}` | `Visible:false` keeps the value in the document and rejects it in a posted form |
| Validation | `{"Name":{"IsRequired":true,"MinLen":2,"MaxLen":128,"Formula":"@UniqueName"}}` | also `MinValue`, `MaxValue`, `IsUnique`, `Type`, `ValidateOnControl` |
| Enum | `{"Priority":{"Items":["Low","High"]}}` or `{"Client":{"Formula":"Clients"}}` | the formula has no `@` and goes to `OnEnumDimension` |
| Computed | `{"CreatedOn":{"Formula":"@Now"}}` | the application gets the name without `@` in `OnComputedDimension` |
| Default | `{"Status":{"Value":"New"}}` | |
| StateMachine | `{"Status":{"States":[{"From":"","To":"New"},{"From":"New","To":"Closed"}]}}` | one `To` per `From`, `""` is a new document |
| Timer | `{"OnCall":"CheckBookings","CallEveryInSec":3600}` | calls `OnTimerDimension`, see [Running](#running) |
| Wizard | `{"Name":{"Page":1,"Layout":"Step1","IsRawPage":true}}` | see the recipe |

### Validation

- A formula like `@UniqueName` is resolved by **`OnComputedDimension`**, not by `OnValidationDimension`. Return `true` when the value is valid.
- `info.AttrValue` is the value, `info.DocID` the document, `info.Collection.Name` the collection.
- `IsRequired` fails when `ExtendDocument` is applied to a collection with this dimension while required attributes are still empty. For pages with extra data check the value in the handler and show a `MessageBox`.
- Validation of the entity does not protect a form template. If data is created through `NewClient`, it needs its own Validation.

### Enum

- The value is checked on every update. A default value which is not in the list gives `Cannot update '' value for 'Product' attribute`.
- When a filter needs an empty choice or "All", add it to the list.

### StateMachine

The platform takes the first item with a matching `From` and compares its `To`. A second item with the same `From` never works. For branching use C#:

```csharp
private static bool CanMoveStatus(string from, string to) =>
    from switch
    {
        "Pending" => to == "Paid" || to == "Cancelled",
        "Paid" => to == "Completed" || to == "Cancelled" || to == "NoShow",
        _ => false
    };
```

## Reserved names

An attribute of a document can not have the name of a setting of any dimension **used by the same collection**, at any level. Only the first document is checked when the database is loaded. `Text` and `Action` are allowed.

| Dimension | Names you can not use |
|-----------|-----------------------|
| UI | `IsRawPage` `FormTitle` `Layout` `MobileLayout` `ControlType` `LayoutLocation` `Width` `Height` `Enabled` `ReadOnly` `Visible` `Style` |
| Validation | `IsRequired` `IsUnique` `Type` `MinLen` `MaxLen` `MinValue` `MaxValue` `Formula` `SkipValidation` `ValidateOnControl` |
| Enum | `Items` `Formula` |
| Computed | `Formula` `Calculation` |
| Sort | `Index` `Sort` `Enabled` `IsAscending` `OrderNumber` |
| Security | `Formula` `Allow` `Disallow` `Write` `Read` |
| StateMachine | `States` `From` `To` |
| Workflow | `Steps` `From` `To` `Role` `DeadlineInHours` `OnTransition` `OnDeadline` |
| Wizard | `Page` `Layout` `MobileLayout` `IsRawPage` |
| Pagination | `Docs` `Page` `Size` `Attrs` `IsAlign` |
| Menu | `Items` `HideOnReadOnly` `Submit` `Formula` |
| Timer | `OnCall` `CallEveryInSec` `CallEveryInMin` `CallEveryInHours` `CallEveryDayAt` `LastCallTime` |
| Event | `OnClick` `OnDoubleClick` `OnChange` `OpenForm` `Method` `CollName` `TargetCollName` `Query` |
| Learn | `Description` |
| Reference | `CollectionName` `Attribute` `IsArray` `IsEmbedded` |

Default, History, Language, Migration and Template are not checked. For other dimensions see `DefaultStorageBuilder.cs` in the platform.

Good replacements: `Type` becomes `MovementType`, `From` and `To` become `StartsOn` and `EndsOn`.

## Layouts

A layout is html with aliases. It is bound to the document of the opened form.

| Alias | Meaning |
|-------|---------|
| `@Header.Partial` | includes `Layouts/Header.html` |
| `@StartForm`, `@EndForm`, `@Styles` | form tag and styles of the platform, once per page |
| `@X.Value` | value, not escaped |
| `<input @X.TextBox>` | edit box, also works with `type="date"` |
| `<textarea @X.RichTextBox>@X.Value</textarea>` | text |
| `<select @X.ComboBox>@X.ComboBoxItems</select>` | choice, needs Enum |
| `@X.ClickUrl` | link which calls `OnEventDimension` |
| `@X.ClickSubmit` | the same, but posts the form first |
| `@SavePageScript`, `@CancelPageScript` | for `onclick` of buttons |
| `@NextPageScript`, `@PrevPageScript` | steps of a wizard |
| `@BaseUrl/@AppName/?tag=Tickets` | link to a screen, starts a new session of the application |

The `control` tag:

```html
<!-- fields of the document -->
<control attr="">
    <h1>@Title.Value</h1>
</control>

<!-- shown only when the attribute exists and is not null, aliases have no name inside -->
<control attr="AddTicket">
    <a href="@ClickUrl">New ticket</a>
</control>

<!-- rows of an array -->
<control attr="Rows" repeatable="true">
    <tr>
        <td><a href="@OpenTicket.ClickUrl">@Number.Value</a></td>
    </tr>
</control>
```

- Inside a `control` with a name use `@Top.X.TextBox` to reach an attribute of the root.
- A null attribute hides its `control`. This is the way to hide a button: `AddTicket = IsCustomer ? "New ticket" : null`.
- Every alias has to have its attribute in the document.
- A date input needs `yyyy-MM-dd`, but the platform prints the time too. The shared `Footer.html` of the reference projects cuts it with a small script, a time input is treated in the same way in Booking *(not run)*.
- Single line fields for free text are `<textarea rows="1">`, `Footer.html` stops Enter in them. *(not run)*

## Application class

Base class: `BaseApplication` without users, `DashboardApplication` with users. The second one works with the collection `Users` (`Name`, `Password`, `Role`).

| Override | When it is called | Returns |
|----------|-------------------|---------|
| `OnStart` | new session | |
| `OnEventDimension` | click, `info.Action` is the attribute | `bool` |
| `OnEnumDimension` | list of choices, `info.Variable` is the formula | `List<string>` |
| `OnComputedDimension` | Computed and Validation formulas | `object` |
| `OnSecurityDimension` | Security formula | `bool` |
| `OnMovePageDimension` | next or previous page of a wizard | `true` to move |
| `OnTimerDimension` | Timer | `bool` |

Always finish the `switch` with a call to the base method. `Logout` and other built in actions are handled there.

### Opening forms

```csharp
// new document: template NewTicket, stored in Tickets
CreateNewDocFor("NewTicket", "Tickets").OpenForm(onSave: result => OpenTicket(result.TargetDocID));

// existing document
DocsWhere("Clients", clientID).OpenForm(onSave: result => Clients());

// form which does not store anything itself
FirstDocOf("Login").ToCollection().OpenForm(onSave: result => Check(result.FindFirstValue("Name")));

// page built in code
new { Title = "Tickets" }.ToCollection("TicketList")
                         .SetUIDimension("{'Layout':'Tickets','IsRawPage':true}")
                         .MergeToArrayPath(rows, "Rows")
                         .OpenForm();
```

`FormResult` has `DocID`, `TargetDocID`, `FindFirstValue`, `Value`, `Collection`. It has no `SelectOne`, use `result.Collection.GetFirstDoc().SelectOne<T>()`.

## Recipes

### Screen with a list

A page is a snapshot: after a change open it again. Close old forms first, otherwise the stack grows.

```csharp
private bool Tickets()
{
    CloseAllForms();

    var rows = DocsOf("Tickets").GetDocIDs()
                                .Select(x => (ID: x, Ticket: DocsWhere("Tickets", x).SelectOne<Ticket>()))
                                .Select(x => new
                                {
                                    x.ID,
                                    Subject = Html(x.Ticket.Subject),
                                    OpenTicket = "Open"
                                });

    return new
    {
        AddTicket = "New ticket"
    }
    .ToCollection("TicketList")
    .SetUIDimension("{'Layout':'Tickets','IsRawPage':true}")
    .MergeToArrayPath(rows, "Rows")
    .OpenForm();
}

// ID of the clicked row
private static uint GetRowID(EventInfo info) =>
    uint.Parse(info.Collection
                   .GetWhere(info.AttrPath)
                   .Value("{'Rows':[{'ID':$}]}"));
```

### Escaping

```csharp
private static string Html(string value) =>
    (value ?? "").Replace("&", "&amp;")
                 .Replace("<", "&lt;")
                 .Replace(">", "&gt;")
                 .Replace("\"", "&quot;")
                 .Replace("'", "&#39;");
```

Do not escape values which go to an edit form: they would be saved escaped.

### Unique name

`Validation`: `{"Name":{"IsRequired":true,"Formula":"@UniqueClient"}}`, both in `Clients` and `NewClient`.

```csharp
private bool IsUniqueClient(ComputedInfo info)
{
    var docIDs = DocsWhere("Clients", "{'Name':@Name}", info.AttrValue.ToString()).GetDocIDs();

    return info.Collection.Name == "Clients" ? docIDs.All(x => x == info.DocID) : !docIDs.Any();
}

public override object OnComputedDimension(ComputedInfo info) =>
    info.Variable switch
    {
        "UniqueClient" => IsUniqueClient(info),
        _ => base.OnComputedDimension(info)
    };
```

### Sign in and roles

```csharp
private string Role => DocsWhere("Users", "{'Name':@UserName}").Value("{'Role':$}");

private bool IsManager => !Context.User.IsGuest && Role == "Manager";

private bool OpenLogin() =>
    FirstDocOf("Login").ToCollection().OpenForm(onSave: result =>
    {
        if (TryLogin(result.FindFirstValue("Name"), result.FindFirstValue("Password")))
        {
            Tickets();
        }
        else
        {
            MessageBox("Wrong name or password.",
                       "Sign in",
                       MessageBoxButtonType.Ok,
                       onClose: x => OpenLogin());
        }
    });

public override void OnStart()
{
    if (TryAutoLogin())
    {
        Tickets();
    }
    else
    {
        OpenLogin();
    }
}
```

- `TryAutoLogin` signs in from cookies. It is needed on every start, because a link with `?tag=` starts a new session.
- Sign out with an attribute `Logout` and `@ClickUrl`, the base class does the rest. Do not write your own sign out: the session is dropped and the next form fails.
- With a public part check `UrlTag` first and ask for a sign in only for staff screens, see `Booking` *(not run)*.

### Confirmation

```csharp
private bool DeleteClient(uint clientID) =>
    MessageBoxYesNo("Delete this client?",
                    "Delete client",
                    onSave: result =>
                    {
                        DelDoc("Clients", clientID);

                        Clients();
                    });
```

### Wizard *(not run)*

The collection `NewBooking` has one document and a Wizard dimension, every attribute has its page and layout.

- `@NextPageScript` validates and saves the current page, then calls `OnMovePageDimension`. Return `false` to stay on the page.
- Attributes of other pages can be hidden from queries on the form. Keep the finished steps in private fields of the application: `info.FindFirstValue("Service")` in `OnMovePageDimension` when `info.IsNextPage`.
- The save button works only on the last page.
- Check everything again on save: a slot could be taken in the meantime.

### External services *(not run)*

- All calls are in `public static class Integrations`, methods get the application: `Integrations.SendSms(this, phone, text)`.
- `REST.Post(url, "key", "value", ...)` sends a form, `REST.Post(url, json)` sends JSON, `REST.AddHeader(name, value)` adds a header. Remove the header after the call.
- A failed call throws. Tell "the provider said no" from "no answer": do not cancel a paid order because of a network error.
- Never ask for a card number. Create a payment page of the provider, open it by a link and check the payment on the server when the client returns.
- `Context.InstanceUrl` is only a path. Keep the public address of the server in `Config`.
- Add a test mode in `Config`, so the application can be used without keys.

## Errors and their causes

| Message | Cause |
|---------|-------|
| `[ER-1154] Collection with Name = X is not found` | Usually the database was not loaded. Check reserved names, JSON and IDs in **all** collections, then the name of the collection. The real error is in `Database.ValidationError` |
| `[ER-1091] ... predefined dimension attribute` | Reserved name |
| `[ER-1090] ... disallowed ... attribute` | Unknown setting in a dimension file |
| `[ER-1089] ... only one document with ID=0` | A dimension file is not `0000000000.json` |
| `[ER-1003] Computed ... not found` | No case in `OnComputedDimension`, also for a Validation formula |
| `[ER-1170] ... attribute is required` when a form opens | `IsRequired` together with `ExtendDocument` |
| `[ER-1170] ... EnumError ... Cannot update` | The value is not in the list of Enum |
| `[ER-1004] ... event action not found` | No case in `OnEventDimension`, or the `switch` does not return for this action |
| `[ER-1168] Amount of parameters doesn't match` | A query has more `@Names` than values |
| `[ER-1021] control is not visible` | A form posted an attribute with `Visible:false` |
| `Method not found` at start | The application was built with another version of the platform. Rebuild it |
| Text is cut after a quote | `TextBox` with a quote in the value, use `textarea` |

A change is not visible: the web server registers assemblies at start, restart it after a build.

## Running

- **Sandbox** (Windows): set `AppName` in `FractalPlatform.Sandbox/appsettings.json`, build the solution, start the project.
- **Deployment** uploads to a server. With `AppNames: null` it uploads every application of the listed assemblies.
- **Timers** are started by Sandbox. In the web server the call is commented out (`TimedHostedService.cs`, checked in December 2026), so a scheduled job does not run there.

## Reference projects

| Project | Look here for | State |
|---------|---------------|-------|
| `FractalPlatform.RealWorld` | public site, feeds, tags, Security dimension | older than this guide |
| `FractalPlatform.TaskTracker` | smallest application: one collection, no users | scenarios passed, forms changed later |
| `FractalPlatform.InvoiceManager` | users and roles, lines inside of a document, StateMachine | scenarios passed, forms changed later |
| `FractalPlatform.Helpdesk` | visibility by role, conversation, dashboard | scenarios passed, forms changed later |
| `FractalPlatform.Inventory` | journal and calculated stock, filters, Excel file | scenarios passed in part, forms changed later |
| `FractalPlatform.Booking` | public pages, wizard, payment, SMS, timer | only built, never run |

"Forms changed later" means that single line fields were replaced with `textarea` after the check.
