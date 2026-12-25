# How to build an application on Fractal Platform

This guide was written from the source code of the platform and from building five applications. Statements marked with *(not run)* come from reading the code only and were not checked in a running application.

Short rules and a checklist are in [AGENTS.md](../AGENTS.md). How to run and test an application without UI is in [Sandbox.md](Sandbox.md). Suspected bugs of the platform are collected in [PlatformIssues.md](PlatformIssues.md).

> Issues 001, 002, 003, 004, 007, 008, 009, 016, 017 and 018 are fixed in the platform, and `Bin/` has these fixes since 2026-12-25 (commit `0f7e0a53` of the platform). Workarounds in this guide were written for the version before them. They should still work, but they were not checked again one by one.
>
> Because of these fixes set `'ControlType':'Raw'` for a grid column or a control which shows html made by the application (see `IsOverdue` in `TaskTracker`), and write `user:Bob`, not `Bob`, for a user in `Allow` of Security. Pass an object as a parameter of a query, not JSON in a string: `Update("{'History':[Add,@Item]}", item)`. A string is inserted as a text.

- [How an application works](#how-an-application-works)
- [Files of a project](#files-of-a-project)
- [Data and queries](#data-and-queries)
- [Aspects first](#aspects-first)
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
  Layouts/                          only when a page has own html
    Header.html, Footer.html        shared parts
    <Screen>.html
```

References in the csproj point to `..\..\Bin\*.dll`, so a project works only inside `Projects/`.

Kinds of collections:

| Kind | Example | Purpose |
|------|---------|---------|
| Entity | `Tickets` | stored data |
| Form | `NewReply`, `NewBooking` | one empty document for a form which is not an entity: a wizard, a reply |
| Page | `Dashboard` | one document: captions of buttons and counters filled by Computed |
| Settings | `Config` | one document with settings of the application |

## Data and queries

Queries are JSON with single quotes, `$` marks the value to read, `@Name` is a parameter. Parameters are matched by order.

```csharp
// read
var email = DocsWhere("Users", "{'Name':@Name}", name).Value("{'Email':$}");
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
- A date saved in a form is shown in a list with its time: `2026-12-23T00:00:00`. The platform has no format for it.
- **A text like `09:00` is a date for the platform.** It gets a calendar and comes back as `2026-12-25T09:00:00`. Store working hours as numbers (`9`, `17.5`), give a time field `"ControlType":"TextBox"`.
- To list documents together with their IDs take `GetDocIDs()` and then `SelectOne` for every ID.
- Documents refer to each other by name in the reference projects. When a name is changed, update the documents which refer to it, see [Renaming](#renaming).

## Aspects first

The platform separates two kinds of logic:

- **Scenario**: what the user does. Open a form, add a comment, close a ticket. This is C#.
- **Aspect**: what is true around every action. Who may see it, what is valid, what is calculated, how it is shown. This is a dimension.

Engine calls dimensions before and after every read and write of a collection, so an aspect works for forms and for queries from C#. Before you write C#, check whether a dimension already does it:

| Need | Dimension | Write C# only for |
|------|-----------|-------------------|
| Show or hide a button or a field by role | Security | a rule which depends on data: a formula in `OnSecurityDimension` |
| Make a field read only for a role | Security with `Write` | |
| Required, length, range | Validation | rules over several fields or documents |
| Date, author, counters | Computed | the calculation itself |
| Initial values | Default | |
| List of choices | Enum with `Items` | a list from a collection |
| Statuses in one line | StateMachine | branching |
| Pages of a long list | Pagination | |
| Search box above a list, finds calculated values too | Filter with `{}` | |
| Order of controls, columns and rows | Sort | |
| Update of other documents after a change | Change | the update in `OnChangeDimension` |
| Colors of all forms | `GlobalDimensions/Theme` | |
| Several languages *(not run)* | Language | |

The syntax is in `Dimensions/<Name>.md` of the platform documentation.

Screens follow the same order:

1. **Standard form.** `OpenForm()` without a layout draws a form with editing from the document. Enough for administration, settings and dictionaries.
2. **Standard form with dimensions.** UI, Sort, Enum, Filter, Pagination change it without html. Four of the five small reference projects have no html at all.
3. **Own layout.** Only for pages which visitors see all the time, or when the prompt asks for a special design.

Aspects can affect each other and the data. Know these cases:

- A setting name can not be used as an attribute name, see [Reserved names](#reserved-names).
- Dimensions belong to one collection. A separate collection `NewTicket` would need copies of them, so create documents from the entity itself: `CreateNewDocFor("Tickets", "Tickets")`, see [Entity](#entity-without-html).
- The same rules work for C#: a query of a user can not write what the user can not write.
- `Change` can not update the document which is being saved: the write is lost without an error. Update other documents only.
- `Template` on an object breaks loading of the whole database.

### What formulas see

Found by running the reference projects. The build and a check of one form do not show these cases:

- **In the form of a new document formulas get the first stored one.** While the form is being opened, `info.Collection` is the collection of the database and `info.DocID` is 1. Set a private field `_isNew = true` before `CreateNewDocFor`, clear it in `OpenForm(onClose: ...)`, and let the formulas of Security and Enum check it. See `Helpdesk`.
- **A filter of any user changes what formulas read.** While somebody searches in a list, `info.Collection` and `info.FindFirstValue` give only found values, in sessions of other users too. In formulas of Computed, Security and Enum read the stored document: `DocsWhere("Invoices", info.DocID)`. Validation of a form is not affected.
- **Do not keep a query object.** After another query it can give another document. Take the ID first: `var bookingID = booking.GetFirstID();`. This mistake showed a booking of another client.
- **Do not refresh a list with `NeedReloadData`.** It repeats the last query of the session, not the query of the list: a list of tickets showed the collection `Users`. Open the list again.
- **`SelectOne` and `Select` do not convert `true` to `string`.** A boolean attribute needs a `bool` property. Numbers and dates can be read as strings.
- `IsUnique` does not see other documents in the form of a new one, the user gets an error page after the save. Add a formula, see [Unique name](#unique-name).
- `IsRequired` breaks `ExtendDocument` when required attributes are empty.

### Security

```json
{
  "Secret": { "Allow": { "Read": ["Manager"], "Write": ["Manager"] } },
  "Priority": { "Allow": { "Write": ["Manager"] } },
  "AddTicket": { "Disallow": { "Read": ["Guest"] } },
  "EditTicket": { "Formula": "IsOwner" },
  "Comments": [
    { "RemoveComment": { "Formula": "IsCommentOwner" } }
  ]
}
```

- `Allow` alone is strict: everybody else is denied. `Disallow` alone denies only the listed roles.
- `Read` denied: the attribute is not in the form, a `control` around it is not drawn, and a forged click on it does not call `OnEventDimension`.
- `Write` denied: the field is read only and a forged post gives `[ER-1024]`.
- The names are roles or user names. A guest is `Guest`.

Roles come from the array **`Roles`** of the user document. A string `Role` is not read by the engine:

```json
{ "Name": "Maria", "Password": "demo", "Roles": ["Manager"] }
```

A rule which depends on data is a formula without `@`:

```csharp
public override bool OnSecurityDimension(SecurityInfo info)
{
    // the same formula is called for reading and for writing, only visibility is limited here
    if (info.OperationType != OperationType.Read)
    {
        return true;
    }

    return info.Variable switch
    {
        "IsOwner" => DocsWhere("Tickets", info.DocID).Value("{'Owner':$}") == Context.User.Name,
        "IsCommentOwner" => DocsWhere("Tickets", info.AttrPath).Value("{'Comments':[{'Who':$}]}") == Context.User.Name,
        _ => base.OnSecurityDimension(info)
    };
}
```

A page built in code can have the same aspect: `.SetDimension(DimensionType.Security, "{'AddTicket':{'Allow':{'Read':['Manager']}}}")`.

**Hide data with both `Read` and `Write`.** If a user can write an attribute but not read it, an `Update` of it from C# adds a duplicate and every next write to the collection fails with `[ER-1195]`, for all users. Hiding a button with `Read` only is fine, as nobody updates a button. Saving a form is safe: hidden values stay in the document.

What Security does **not** do:

- **It does not report a denied new value.** Denied attributes of a new document are dropped. A formula which reads the status has to allow writing while the status is still `null`: `(info.Collection.GetDoc(info.DocID).Value("{'Status':$}") ?? "Draft") == "Draft"`.
- **It does not report a denied query.** In C# a denied attribute reads as `null` and a denied `Update` changes nothing without an exception.
- **It does not hide a value from conditions.** `DocsWhere("Tickets", "{'Secret':@Value}", value).Any()` finds the document even when the user can not read `Secret`. Do not build a search over such attributes.
- **It does not choose documents.** A user who opens somebody else's document by its ID passes, if the attributes are not limited. Check the owner of the document in the method which opens it.
- **It does not know your page snapshot.** If the button is on a page built in code, the rules of `Tickets` do not protect it. Give the page its own Security or check in the handler.

**Names are roles too.** A user with the name `Manager` passes `Allow: ["Manager"]`, and a user with the name `System` passes every rule. `@UniqueUser` of the base class does not forbid them. If the application has a registration, forbid these names:

```csharp
private static readonly string[] _reservedNames = { "System", "Guest", "Manager", "Admin" };

public override object OnComputedDimension(ComputedInfo info) =>
    info.Variable switch
    {
        "AllowedUser" => !_reservedNames.Contains(info.AttrValue.ToString().Trim(), StringComparer.OrdinalIgnoreCase)
                         && !DocsWhere("Users", "{'Name':@Name}", info.AttrValue.ToString()).Any(),
        _ => base.OnComputedDimension(info)
    };
```

Use `"Formula": "@AllowedUser"` in place of `@UniqueUser` in the Validation of `NewUser`.

## Dimensions

The ones used most:

| Dimension | JSON | Notes |
|-----------|------|-------|
| UI | `{"Layout":"TicketForm","IsRawPage":true,"Status":{"Visible":false}}` | `Visible:false` keeps the value in the document and rejects it in a posted form |
| Validation | `{"Name":{"IsRequired":true,"MinLen":2,"MaxLen":128,"Formula":"@UniqueName"}}` | also `MinValue`, `MaxValue`, `IsUnique`, `Type`, `ValidateOnControl` |
| Enum | `{"Priority":{"Items":["Low","High"]}}` or `{"Client":{"Formula":"Clients"}}` | the formula has no `@` and goes to `OnEnumDimension` |
| Security | `{"AddTicket":{"Allow":{"Read":["Manager"]}}}` | see [Security](#security) |
| Computed | `{"CreatedOn":{"Formula":"@Now"}}` | the application gets the name without `@` in `OnComputedDimension` |
| Default | `{"Status":{"Value":"New"}}` | |
| StateMachine | `{"Status":{"States":[{"From":"","To":"New"},{"From":"New","To":"Closed"}]}}` | one `To` per `From`, `""` is a new document |
| Timer | `{"OnCall":"CheckBookings","CallEveryInSec":3600}` | calls `OnTimerDimension`, see [Running](#running) |
| Wizard | `{"Name":{"Page":1}}` | see the recipe |
| Sort | `{"Date":{"Index":1,"Sort":{"Enabled":true,"IsAscending":true,"OrderNumber":0}}}` | without it attributes are in alphabetical order |
| Filter | `{}` | search box above a list |
| Pagination | `{"Docs":20}` | |
| Change | `{"Name":{"OnUpdate":"RenameClient"}}` | calls `OnChangeDimension`, its result can not reject the change |

Settings of UI for standard forms:

| Setting | Result |
|---------|--------|
| `"Style":"Hide:Number,Remove"` | columns which are not in the list, `Number` is the ID of the document |
| `"Style":"Save:false;Cancel:false"` | a form without these buttons |
| `"ReadOnly":true` | the whole form or one field, `"Status":{"ReadOnly":false}` opens one field again |
| `"ControlType":"Button"` | the attribute is a button with its value as the caption. Set it for every button: on the root it replaces the controls of all attributes |
| `"ControlType":"Label"` | prints html of the value, for example a link to a file |

### Validation

- A formula like `@UniqueName` is resolved by **`OnComputedDimension`**, not by `OnValidationDimension`. Return `true` when the value is valid.
- `info.AttrValue` is the value, `info.DocID` the document, `info.Collection.Name` the collection.
- `IsRequired` fails when `ExtendDocument` is applied to a collection with this dimension while required attributes are still empty. For pages with extra data check the value in the handler and show a `MessageBox`.
- `IsUnique`, `MinValue` and `MaxValue` need no code, they work inside of arrays too.
- **Standard forms print values as is.** A quote ends the value of an edit box: the rest is lost with the next save, and an attribute can be injected. Reject `<` and `"` in every edit box: `"NoTagsOrQuotes" => !info.AttrValue.ToString().Any("<\"".Contains)`. Reject `'` too in names which are shown in a list of Enum. For a `RichTextBox` it is enough to reject `<`.
- The user sees the name of the formula in the tooltip of the red field, so give it a clear name.

### Enum

- The value is checked on every update. A default value which is not in the list gives `Cannot update '' value for 'Product' attribute`.
- When a filter needs an empty choice or "All", add it to the list.

### StateMachine

The platform takes the first item with a matching `From` and compares its `To`. A second item with the same `From` never works. For branching use an Enum with a formula: it offers only allowed statuses and rejects a forged one.

```csharp
private static List<string> GetNextStatuses(string status) =>
    status switch
    {
        null => new() { "Pending" }, // new document
        "Pending" => new() { "Pending", "Paid", "Cancelled" },
        "Paid" => new() { "Paid", "Completed", "Cancelled", "NoShow" },
        _ => new() { status }
    };

public override List<string> OnEnumDimension(EnumInfo info) =>
    info.Variable switch
    {
        "NextStatuses" => GetNextStatuses(info.Collection.GetDoc(info.DocID).Value("{'Status':$}")),
        _ => base.OnEnumDimension(info)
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

`Number` is not reserved, but a list already has this column for the ID of a document. A text attribute with this name breaks the list.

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
| `<button @NextPageButton>`, `@PrevPageButton`, `@SavePageButton`, `@CancelPageButton` | buttons of a wizard, the ones which are not needed on a page are hidden |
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
- Put every `control` tag, `@StartForm` and `@EndForm` on its own line. Several of them on one line give `[ER-1204]`.
- A null attribute hides its `control`: `CloseTicket = isClosed ? null : "Close"`. Use it for the state of a document, and Security for roles.
- Every alias has to have its attribute in the document.
- A date input needs `yyyy-MM-dd`, but the platform prints the time too. On an own page cut it with a small script, standard forms have a calendar.
- Single line fields for free text are `<textarea rows="1">`.

## Application class

Base class: `BaseApplication` without users, `DashboardApplication` with users. The second one works with the collection `Users` (`Name`, `Password`, `Roles`).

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
// new document with all dimensions of the entity
CreateNewDocFor("Clients", "Clients").SetDocument("{'Name':'','Phone':''}").OpenForm();

// list: a click opens a document, it is saved without code. One document is opened at once, for no documents nothing is opened
DocsOf("Clients").OpenForm();

// the same data only for reading
DocsOf("Movements").ExtendUIDimension("{'ReadOnly':true}").OpenForm();

// form which does not store anything itself
FirstDocOf("NewReply").ToCollection().OpenForm(onSave: result => AddReply(result.FindFirstValue("Text")));

// page built in code
new { Title = "Tickets" }.ToCollection("TicketList")
                         .SetUIDimension("{'Layout':'Tickets','IsRawPage':true}")
                         .MergeToArrayPath(rows, "Rows")
                         .OpenForm();
```

`FormResult` has `DocID`, `TargetDocID`, `FindFirstValue`, `Value`, `Collection`. It has no `SelectOne`, use `result.Collection.GetFirstDoc().SelectOne<T>()`.

## Recipes

### Entity without html

Buttons, calculated and default values are attributes of `Default`, they are not stored in documents:

```
Default:   { "Total": { "Value": 0 }, "Remove": { "Value": "Delete" } }
Computed:  { "Total": { "Formula": "@Total" } }
UI:        { "Style": "Hide:Number,Remove", "Total": { "ReadOnly": true }, "Remove": { "ControlType": "Button" } }
Security:  { "Remove": { "Formula": "CanRemove" } }
```

```csharp
public override bool OnEventDimension(EventInfo info) =>
    info.Action switch
    {
        "Remove" => MessageBoxYesNo("Delete this document?", "Delete", onSave: result =>
        {
            DelDoc(info.Collection.Name, info.DocID);
            ReopenList(info.Collection.Name);
        }),
        _ => base.OnEventDimension(info)
    };
```

- The save button of a form refreshes the list behind it. A query does not, so close the forms and open the list again:

```csharp
private bool ReopenList(string collName)
{
    CloseAllForms();
    OnLogin(null); // opens the dashboard

    return DocsOf(collName).OpenForm();
}
```

- Rows of a nested array are opened with a double click. The first row in `SetDocument` has to be valid: with an empty required attribute the save fails and leaves a part of the document in the database.
- A button which changes a status calls `SaveForm()` to keep changed rows, updates the document with a query and opens the list again.
- Values of the opened document: `info.Collection.GetDoc(info.DocID).SelectOne<Invoice>()`. A row of an array: `info.Collection.GetWhere(info.AttrPath).Value("{'LineItems':[{'Qty':$}]}")`.
- Several counters can have one formula, `info.AttrPath.LastPath` is the name of the attribute.

### Renaming

`Change`: `{"Name":{"OnUpdate":"RenameClient"}}` in `Clients`.

```csharp
public override bool OnChangeDimension(ChangeInfo info) =>
    DocsWhere("Invoices", "{'Client':@OldName}", info.BeforeValue).Update("{'Client':@NewName}", info.AfterValue);
```

If Security protects `Invoices.Client`, the update is denied too. Allow it with a private flag in the formula, see `InvoiceManager`.

### Page with a list

Only for own html. Standard lists need no code.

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

`Validation`: `{"Name":{"IsRequired":true,"IsUnique":true}}`. A formula is needed only for a rule over several collections or attributes.

In the form of a new document `IsUnique` finds nothing, so the reference projects add a formula. `_isNew` is set while such a form is open:

```csharp
private bool IsUnique(ComputedInfo info) =>
    !info.AttrValue.ToString().Any("<\"'".Contains) &&
    !(_isNew && DocsWhere(info.Collection.Name, "{'Name':@Name}", info.AttrValue).Any());
```

### Sign in and roles

`DashboardApplication` has the sign in form and the action `Logout`, no collection `Login` is needed.

```csharp
public override void OnLogin(FormResult result) => FirstDocOf("Dashboard").OpenForm();

public override void OnStart()
{
    if (TryAutoLogin())
    {
        OnLogin(null);
    }
    else
    {
        Login();
    }
}
```

`Dashboard` is one document with captions of buttons (`"NewClient": "New client"`). Its Security hides buttons of other roles and rejects forged clicks.

- Show and hide things by role with [Security](#security). `Context.User.HasRole("Manager")` is for the scenario: which documents to list.
- `TryAutoLogin` signs in from cookies. It is needed on every start, because a link with `?tag=` starts a new session.
- Sign out with a button `Logout`, the base class does the rest. Do not write your own sign out: the session is dropped and the next form fails.
- With a public part check `UrlTag` first and ask for a sign in only for staff screens, see `Booking`.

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

### Wizard

The collection `NewBooking` has one empty document. One layout is enough for all pages:

```
Wizard:  { "Service": { "Page": 1 }, "Date": { "Page": 2 } }
UI:      { "Layout": "Step", "IsRawPage": true, "Service": { "LayoutLocation": "Fields" }, "Date": { "LayoutLocation": "Fields" } }
```

```html
<table>
    @Fields
</table>
<button @PrevPageButton>Back</button>
<button @NextPageButton>Next</button>
<button @SavePageButton>Book</button>
```

- `FirstDocOf("NewBooking").ToCollection().OpenForm(onSave: ...)` opens it, `result.Collection.GetFirstDoc().SelectOne<Visit>()` reads all pages.
- Values of other pages in a formula: `info.Collection.GetDoc(info.DocID).Value("{'Barber':$}")`. `FindFirstValue` sees only the current page.
- `OnMovePageDimension` is needed only to stop on a page, `false` stays on it.
- Check everything again on save: a slot could be taken in the meantime.

### External services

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
| `[ER-1204] Did you miss wrap X.Value in <control> tag` | An alias outside of a `control`, or several `control` tags on one line |
| `[ER-1168] Amount of parameters doesn't match` | A query has more `@Names` than values |
| `[ER-1024] ... control is read only` | A form posted an attribute with denied `Write` |
| `[ER-1235] ... control not found` | A click on an attribute which this user can not see |
| `[ER-1195] Storage is not valid` | C# wrote an attribute which the user can not read, see [Security](#security). Restart the application |
| `[ER-1021] control is not visible` | A form posted an attribute with `Visible:false` |
| `Method not found` at start | The application was built with another version of the platform. Rebuild it |
| Text is cut after a quote | `TextBox` with a quote in the value, use `textarea` |

A change is not visible: the web server registers assemblies at start, restart it after a build.

## Running

Use `Log("text {0}", value)` of the application to see what happens in the code. Messages are in the tab Logs of FractalStudio and in `GET /logs` of [Sandbox](Sandbox.md#reading-data). The tab Profiler of FractalStudio and `/profile/dimensions` of Sandbox show the order and time of dimensions, for one collection or for the whole database.

- **Sandbox** (Windows): set `AppName` in `FractalPlatform.Sandbox/appsettings.json`, build the solution, start the project.
  `InterfaceType` chooses what it shows: `Win` - WinForms controls, `Web` - the same html pages as the web server, in a WebView2 window and on `http://127.0.0.1:8123`, `None` - no interface: forms stay in memory as `DOMForm`, a REST service on `http://127.0.0.1:8123` shows them as JSON and raises their events, also for several user sessions at once. It is the way for an agent to run and test an application, see [Sandbox.md](Sandbox.md). `Web` with `--Api=true` lets an agent control the browser: screenshots, clicks, problems of a layout and time. `Web` needs a `Bin` with html rendering (`BaseRenderForm`, `RenderLayout`).
- **Deployment** uploads to a server. With `AppNames: null` it uploads every application of the listed assemblies.
- **Timers** are started by Sandbox. In the web server the call is commented out (`TimedHostedService.cs`, checked in December 2026), so a scheduled job does not run there.

## Reference projects

| Project | Look here for | State |
|---------|---------------|-------|
| `FractalPlatform.RealWorld` | Security with formulas, Computed, public site, feeds | older than this guide |
| `FractalPlatform.TaskTracker` | smallest application: one collection, no users, a list with a button | scenarios passed |
| `FractalPlatform.InvoiceManager` | roles, lines inside of a document, totals, StateMachine, renaming | scenarios passed |
| `FractalPlatform.Helpdesk` | visibility by role, conversation, dashboard | scenarios passed |
| `FractalPlatform.Inventory` | journal and calculated stock, file for download | scenarios passed |
| `FractalPlatform.Booking` | public pages with own html, wizard, payment, SMS, timer | scenarios passed, payment and SMS only with a local stub |

The last five projects are built from standard forms and dimensions, only the public pages of Booking have own html. All of them were run in the web server in December 2026: sign in, roles, forged requests, statuses, renaming, search, wizard, payment and the hourly job.
