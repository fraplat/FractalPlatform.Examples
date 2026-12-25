# Issues of the platform core

Incidents met while building applications which look like bugs of the platform, and wishes for the core. AI agents add entries here. The owner of the platform decides what to change.

## When to add an entry

- The application follows the documentation, but the platform loses data, shows data of another user, fails, or gives a misleading error.
- A workaround was needed for something that the platform should do itself.

Do not add mistakes of an application, or guesses which were not checked at least in the source code. First look for the same case below: if it is there, add the new application to its "Seen in" line.

Do not change the platform because of an entry. Make a workaround in the application, describe it in [ProjectGuide.md](ProjectGuide.md) if other applications need it, and tell the user about the new entry.

Do not write passwords, keys or personal data here.

## Format

Take the next free number and add the entry to the end of its section. Numbers are never reused.

```markdown
### 000. Short name of the problem

- **Status:** new
- **Severity:** critical | major | minor
- **Seen in:** application, date, commit of the platform
- **Evidence:** reproduced | source code only
- **What happens:** steps, expected and actual result, code of the error
- **Where:** file and method of the platform. Write "suspected" if it was not proved
- **Workaround:** what the application does now
- **Wish:** what to change in the core
```

- **Severity:** critical is a leak or a loss of data, major is a failure or a wrong result, minor is inconvenience.
- **Status:** `new`, `accepted`, `fixed` (add the commit) or `rejected` (add the reason). Agents write `new` only, the owner changes it. After a fix check the case again and remove the workaround from the guide.

Paths are relative to `src/` of the `FractalPlatform` repository. Line numbers are not given, they change.

## Suspected bugs

### 001. A filter of one user changes data for other users

- **Status:** new
- **Severity:** critical
- **Seen in:** InvoiceManager, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced
- **What happens:** A manager types a text in the Filter box of the list of invoices. While the filter is set, an accountant in another session opens an invoice which does not match it, and the button "Mark as Paid" is missing: formulas get empty values from `info.Collection`. It comes back when the manager clears the filter.
- **Where:** `FractalPlatform.Database/Dimensions/Filter/FilterDimension.cs`, `SetFilter`: the filter is kept in the field `_filterState` and is also written to `Storage` of the dimension. Suspected: the dimension is shared by all sessions.
- **Workaround:** formulas read the stored document with `DocsWhere("Invoices", info.DocID)`.
- **Wish:** keep the filter in the session or in the form, and do not apply it to `info.Collection` in formulas.

### 002. `NeedReloadData` shows the result of another query

- **Status:** new
- **Severity:** critical
- **Seen in:** Helpdesk, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced
- **What happens:** After a change of a ticket the list behind the form is refreshed with `NeedReloadData`. Instead of tickets it shows the collection `Users` with passwords, which was read by the last query of the session.
- **Where:** `DOMForm.ReloadData` calls `Collection.ReloadData` (`FractalPlatform.Database/Engine/Collection.cs`), which runs the saved `_reloadDataFunc`. Suspected: this function uses the state of the last query, not of the query which opened the form.
- **Workaround:** close the forms and open the list again.
- **Wish:** keep a copy of the query and its parameters for every form.

### 003. Standard forms print values without escaping

- **Status:** new
- **Severity:** critical
- **Seen in:** Helpdesk, InvoiceManager, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced for `"` in an edit box, source code for the other controls
- **What happens:** A value with `"` is cut at the quote in an edit box, and the next save loses the rest. An html attribute or a tag in a text of a user gets to the page of another user. An apostrophe breaks a value in a list of Enum.
- **Where:** `FractalPlatform.Client/App/BaseRenderForm.cs`: `value="` and `<option value='` are followed by the value as is.
- **Workaround:** Validation formulas reject `<`, `"` and `'`, so users can not enter ordinary texts.
- **Wish:** encode html in every control and in `@X.Value`, with a separate way to print trusted html.

### 004. Query parameters are replaced inside of other values

- **Status:** new
- **Severity:** critical
- **Seen in:** Booking, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced for names of parameters, source code for values
- **What happens:** Two cases of one cause. `@CanPay` also replaces the beginning of `@CanPayInTestMode`. A text of a user which contains `@Status` can be changed by the next parameter with this name.
- **Where:** `FractalPlatform.Database/Engine/QueryHelper.cs`, `UserParamsFormat`: `text.Replace(parameters[i], ...)` for every parameter in turn.
- **Workaround:** no name starts with another one, free text is the last parameter.
- **Wish:** replace all parameters in one pass of the regular expression, by their positions.

### 005. Formulas of a new document get the first stored one

- **Status:** new
- **Severity:** major
- **Seen in:** Helpdesk, InvoiceManager, Inventory, Booking, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced
- **What happens:** While the form of `CreateNewDocFor` is being opened, `info.DocID` is 1 and `info.Collection` is the stored collection. Security and Enum formulas use the status of document 1 for the new one.
- **Where:** not found.
- **Workaround:** a private field `_isNew`, which is set while the form is open.
- **Wish:** give the document of the form to formulas, or at least `info.IsNew`.

### 006. `IsUnique` is not checked in the form of a new document

- **Status:** new
- **Severity:** major
- **Seen in:** InvoiceManager, Inventory, Booking, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced
- **What happens:** Save a new client with a name which already exists. Expected: the field is marked, as for an existing document. Actual: a page with the error `ER-1170`.
- **Where:** `FractalPlatform.Database/Dimensions/Validation/ValidationDimension.cs`, the part with `IsUnique` scans `DocumentStorage`. Suspected: for a new document it has only this document.
- **Workaround:** a Validation formula with a query.
- **Wish:** check against the stored collection.

### 007. A query object gives another document after the next query

- **Status:** new
- **Severity:** critical
- **Seen in:** Booking, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced
- **What happens:** `var booking = DocsWhere(...)`, then `booking.GetFirstID()`, another query, and `booking.GetFirstID()` again. The second call gave the ID of another booking, and a client saw a visit of another person.
- **Where:** not found. Suspected: the same state as in issue 002.
- **Workaround:** take the ID once, before other queries.
- **Wish:** a query object keeps its own conditions.

### 008. An update of an attribute without `Read` breaks the collection

- **Status:** new
- **Severity:** critical
- **Seen in:** test application, December 2026
- **Evidence:** reproduced
- **What happens:** A user can write an attribute but not read it. `Update` of it from C# adds a duplicate, and every next write to the collection fails with `ER-1195` for all users until a restart.
- **Where:** the check is in `FractalPlatform.Database/Storages/Storage.cs`. The place which adds the duplicate was not found.
- **Workaround:** deny `Read` and `Write` together.
- **Wish:** look for the existing key without the Security dimension, or reject the update.

### 009. A name of a user works as a role

- **Status:** new
- **Severity:** critical
- **Seen in:** test application, December 2026
- **Evidence:** source code only
- **What happens:** A user who registers with the name `Manager` passes `Allow: ["Manager"]`.
- **Where:** `FractalPlatform.Database/Engine/User.cs`, `HasRole` compares the argument with `Name` first. `SecurityDimension` uses it.
- **Workaround:** forbid names of roles, `System` and `Guest` in the registration.
- **Wish:** separate users and roles in Security, for example `user:Maria`.

### 010. A failed save leaves a part of a new document

- **Status:** new
- **Severity:** major
- **Seen in:** InvoiceManager, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced
- **What happens:** A new invoice has a row with an empty required attribute. The save ends with an error page, but a half of the document stays in the database.
- **Where:** not found.
- **Workaround:** the first row in `SetDocument` is always valid.
- **Wish:** validate the whole document before the insert, or roll it back.

### 011. Jobs of the Timer dimension do not run in the web server

- **Status:** new
- **Severity:** major
- **Seen in:** Booking, 2026-12-25, `1483a4ff`
- **Evidence:** source code only
- **What happens:** `OnTimerDimension` is never called, so unpaid bookings are not cancelled and reminders are not sent. There is no error.
- **Where:** `FractalPlatform.Client.WebApp/TimedHostedService.cs`: the call of `timerDimension.DoCalls` is commented out.
- **Workaround:** none.
- **Wish:** return the call, or write a warning to the log when an application has a Timer dimension. If it is switched off on purpose, please write the reason here.

### 012. A value with `@` can not be passed to `ExtendDimension`

- **Status:** new
- **Severity:** minor
- **Seen in:** test stand, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced
- **What happens:** `ExtendDimension` with a value which contains `@Name` fails with `ER-1168`.
- **Where:** suspected: `WantQueryExtensions.ExtendDimension` puts values into the text, then `Collection.ExtendDimension` parses parameters of the result again.
- **Workaround:** keep formulas in dimension files.
- **Wish:** parse parameters once.

## Wishes

### 013. The real error of loading a database is hidden

- **Status:** new
- **Severity:** major
- **Seen in:** all five applications, December 2026
- **Evidence:** reproduced
- **What happens:** One wrong JSON file or a reserved name stops loading of the database. The page shows `ER-1154 Collection with Name = X is not found`, often about a correct collection.
- **Where:** the real text and the path of the file are in `Database.ValidationError` (`FractalPlatform.Database/Engine/Database.cs`).
- **Workaround:** check all files, see the table of errors in the guide.
- **Wish:** show `ValidationError` in this message.

### 014. No format for dates in lists

- **Status:** new
- **Severity:** minor
- **Seen in:** TaskTracker, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced
- **What happens:** A date chosen in the calendar is shown in a list as `2026-12-23T00:00:00`.
- **Where:** not found.
- **Workaround:** none.
- **Wish:** a setting `Format` in the UI dimension, or no time for a control `Calendar`.

### 015. `SelectOne` and `Select` do not convert a boolean to a string

- **Status:** new
- **Severity:** minor
- **Seen in:** Inventory, Booking, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced
- **What happens:** `true` in a document and a `string` property in a class give "Boolean cannot be converted to String". Numbers and dates are converted.
- **Where:** not found.
- **Workaround:** a `bool` property.
- **Wish:** convert it too, or name the attribute and the class in the error.
