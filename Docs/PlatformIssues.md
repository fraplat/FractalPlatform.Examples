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

- **Status:** fixed, 2026-12-25, `0f7e0a53`
- **Severity:** critical
- **Seen in:** InvoiceManager, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced
- **What happens:** A manager types a text in the Filter box of the list of invoices. While the filter is set, an accountant in another session opens an invoice which does not match it, and the button "Mark as Paid" is missing: formulas get empty values from `info.Collection`. It comes back when the manager clears the filter.
- **Where:** `FractalPlatform.Database/Dimensions/Filter/FilterDimension.cs`, `SetFilter`: the filter is kept in the field `_filterState` and is also written to `Storage` of the dimension. Suspected: the dimension is shared by all sessions.
- **Workaround:** formulas read the stored document with `DocsWhere("Invoices", info.DocID)`.
- **Wish:** keep the filter in the session or in the form, and do not apply it to `info.Collection` in formulas.
- **Fix:** every collection has its own copy of the filter and of the page, and the filter is not written to the shared storage. Formulas of the same user still see the filtered `info.Collection`.

### 002. `NeedReloadData` shows the result of another query

- **Status:** fixed, 2026-12-25, `0f7e0a53`
- **Severity:** critical
- **Seen in:** Helpdesk, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced
- **What happens:** After a change of a ticket the list behind the form is refreshed with `NeedReloadData`. Instead of tickets it shows the collection `Users` with passwords, which was read by the last query of the session.
- **Where:** `DOMForm.ReloadData` calls `Collection.ReloadData` (`FractalPlatform.Database/Engine/Collection.cs`), which runs the saved `_reloadDataFunc`. `WantQueryExtensions.OpenForm` replaced it with a function which took the last query of the session.
- **Workaround:** close the forms and open the list again.
- **Wish:** keep a copy of the query and its parameters for every form.
- **Fix:** `OpenForm` keeps the copy of the query which opened the form. Before, it was replaced with the last query of the session.

### 003. Standard forms print values without escaping

- **Status:** fixed, 2026-12-25, `0f7e0a53`
- **Severity:** critical
- **Seen in:** Helpdesk, InvoiceManager, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced for `"` in an edit box, source code for the other controls
- **What happens:** A value with `"` is cut at the quote in an edit box, and the next save loses the rest. An html attribute or a tag in a text of a user gets to the page of another user. An apostrophe breaks a value in a list of Enum.
- **Where:** `FractalPlatform.Client/App/BaseRenderForm.cs`: `value="` and `<option value='` are followed by the value as is.
- **Workaround:** Validation formulas reject `<`, `"` and `'`, so users can not enter ordinary texts.
- **Wish:** encode html in every control and in `@X.Value`, with a separate way to print trusted html.
- **Fix:** all standard controls, grids, tooltips and attributes in layouts encode values. Labels and message boxes keep only simple tags like `<br>` and `<b>`. A column or a control with html of the application needs `'ControlType':'Raw'`. **Decision of the owner, 2026-12-25:** `@X.Value` in own layouts keeps printing html, because applications pass html through it. Use the new `@X.EncodedValue` for texts of users.

### 004. Query parameters are replaced inside of other values

- **Status:** fixed, 2026-12-25, `0f7e0a53`
- **Severity:** critical
- **Seen in:** Booking, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced for names of parameters, source code for values
- **What happens:** Two cases of one cause. `@CanPay` also replaces the beginning of `@CanPayInTestMode`. A text of a user which contains `@Status` can be changed by the next parameter with this name.
- **Where:** `FractalPlatform.Database/Engine/QueryHelper.cs`, `UserParamsFormat`: `text.Replace(parameters[i], ...)` for every parameter in turn.
- **Workaround:** no name starts with another one, free text is the last parameter.
- **Wish:** replace all parameters in one pass of the regular expression, by their positions.
- **Fix:** all parameters are replaced in one pass, `@UserName` and `@Now` inside of a text are not replaced. Quotes in names of users and a backslash at the end of a value work too.

### 005. Formulas of a new document get the first stored one

- **Status:** fixed, 2026-12-27, `f4d32326`
- **Severity:** major
- **Seen in:** Helpdesk, InvoiceManager, Inventory, Booking, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced
- **What happens:** While the form of `CreateNewDocFor` is being opened, `info.DocID` is 1 and `info.Collection` is the stored collection. Security and Enum formulas use the status of document 1 for the new one.
- **Where:** not found.
- **Workaround:** a private field `_isNew`, which is set while the form is open.
- **Wish:** give the document of the form to formulas, or at least `info.IsNew`.
- **Fix:** while a form is being opened, `info.Collection` in formulas is the collection of this form, so `info.DocID` 1 is the new document. `info.IsNew` was not added.

### 006. `IsUnique` is not checked in the form of a new document

- **Status:** fixed, 2026-12-27, `f4d32326`
- **Severity:** major
- **Seen in:** InvoiceManager, Inventory, Booking, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced
- **What happens:** Save a new client with a name which already exists. Expected: the field is marked, as for an existing document. Actual: a page with the error `ER-1170`.
- **Where:** `FractalPlatform.Database/Dimensions/Validation/ValidationDimension.cs`, the part with `IsUnique` scans `DocumentStorage`. Suspected: for a new document it has only this document.
- **Workaround:** a Validation formula with a query.
- **Wish:** check against the stored collection.
- **Fix:** unique values of a new document are compared with the stored target collection before the form is closed. The field is marked and the form stays open.

### 007. A query object gives another document after the next query

- **Status:** fixed, 2026-12-25, `0f7e0a53`
- **Severity:** critical
- **Seen in:** Booking, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced
- **What happens:** `var booking = DocsWhere(...)`, then `booking.GetFirstID()`, another query, and `booking.GetFirstID()` again. The second call gave the ID of another booking, and a client saw a visit of another person.
- **Where:** `FractalPlatform.Client/Transport/BaseTransportClient.cs`: all queries of a session shared one list of conditions.
- **Workaround:** take the ID once, before other queries.
- **Wish:** a query object keeps its own conditions.
- **Fix:** every query object has its own conditions and its own collection.

### 008. An update of an attribute without `Read` breaks the collection

- **Status:** fixed, 2026-12-25, `0f7e0a53`
- **Severity:** critical
- **Seen in:** test application, December 2026
- **Evidence:** reproduced
- **What happens:** A user can write an attribute but not read it. `Update` of it from C# adds a duplicate, and every next write to the collection fails with `ER-1195` for all users until a restart.
- **Where:** the check is in `FractalPlatform.Database/Storages/Storage.cs`. `UpdPartDoc` did not see the existing key, because Security hides it, and inserted it again.
- **Workaround:** deny `Read` and `Write` together.
- **Wish:** look for the existing key without the Security dimension, or reject the update.
- **Fix:** the storage finds the hidden key and updates it. The same check showed one more error: a rejected write changed the index, so a search found a value which was not saved. It is fixed too.

### 009. A name of a user works as a role

- **Status:** fixed, 2026-12-25, `0f7e0a53`
- **Severity:** critical
- **Seen in:** test application, December 2026
- **Evidence:** source code only
- **What happens:** A user who registers with the name `Manager` passes `Allow: ["Manager"]`.
- **Where:** `FractalPlatform.Database/Engine/User.cs`, `HasRole` compares the argument with `Name` first. `SecurityDimension` uses it.
- **Workaround:** forbid names of roles, `System` and `Guest` in the registration.
- **Wish:** separate users and roles in Security, for example `user:Maria`.
- **Fix:** `HasRole` checks roles only, `System` and `Guest` can not be used to sign in or register. **Incompatible:** `Allow: ["Bob"]` with a name of a user does not work any more, write `user:Bob`. `Disallow` still accepts names.

### 010. A failed save leaves a part of a new document

- **Status:** fixed, 2026-12-27, `f4d32326`
- **Severity:** major
- **Seen in:** InvoiceManager, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced
- **What happens:** A new invoice has a row with an empty required attribute. The save ends with an error page, but a half of the document stays in the database.
- **Where:** not found.
- **Workaround:** the first row in `SetDocument` is always valid.
- **Wish:** validate the whole document before the insert, or roll it back.
- **Fix:** if the platform refuses a new document, it is deleted completely and its number is free again. An explicit transaction still has to be rolled back by the application.

### 011. Jobs of the Timer dimension do not run in the web server

- **Status:** fixed, 2026-12-27, `f4d32326`
- **Severity:** major
- **Seen in:** Booking, 2026-12-25, `1483a4ff`
- **Evidence:** source code only
- **What happens:** `OnTimerDimension` is never called, so unpaid bookings are not cancelled and reminders are not sent. There is no error.
- **Where:** `FractalPlatform.Client.WebApp/TimedHostedService.cs`: the call of `timerDimension.DoCalls` is commented out.
- **Workaround:** none.
- **Wish:** return the call, or write a warning to the log when an application has a Timer dimension. If it is switched off on purpose, please write the reason here.
- **Fix:** the web server calls `OnTimerDimension` again, `info.Collection` is the collection with the Timer dimension. The first call of an interval timer is made right after the start of the server. Applications in the skip list of `TimedHostedService.cs` are still not called.

### 012. A value with `@` can not be passed to `ExtendDimension`

- **Status:** fixed, 2026-12-27, `f4d32326`
- **Severity:** minor
- **Seen in:** test stand, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced
- **What happens:** `ExtendDimension` with a value which contains `@Name` fails with `ER-1168`.
- **Where:** suspected: `WantQueryExtensions.ExtendDimension` puts values into the text, then `Collection.ExtendDimension` parses parameters of the result again.
- **Workaround:** keep formulas in dimension files.
- **Wish:** parse parameters once.
- **Fix:** a text with `'@Name'` is not a parameter if no values are passed to `SetDimension`, `ExtendDimension`, `SetDocument` or `ExtendDocument`. A value with `@Name` works too.

### 016. A text in braces is inserted into a query as JSON

- **Status:** fixed, 2026-12-25, `0f7e0a53`
- **Severity:** critical
- **Seen in:** test of the platform, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced
- **What happens:** `AddDoc("Cars", "{'Model':@Model}", "{'Inner':'1'}")` saves an object with the attribute `Inner` instead of a text. A user who types `{...}` in a field can add attributes to a document or change a condition of a query.
- **Where:** `FractalPlatform.Database/Engine/QueryHelper.cs`, `IsJson` and `GetParameterValue`.
- **Workaround:** reject a text which starts with `{` in a Validation formula.
- **Wish:** insert strings only as strings, with a separate type for JSON.
- **Fix:** a string is always inserted as a string, with its braces and quotes. The same for a text inside of an object: before, an apostrophe in a property could close the string and add attributes. **Incompatible:** JSON in a string is not inserted as JSON any more, pass an object or `new RawJson(json)`. Four places of the platform and `UTube` did it, they are changed. **Not changed:** forms of the web client still reject a text like `{...}` with `ER-1046`, and `\n` typed as two characters in a parameter becomes a new line.

### 017. `Distinct` does nothing

- **Status:** fixed, 2026-12-25, `0f7e0a53`
- **Severity:** major
- **Seen in:** test of the platform, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced
- **What happens:** `DocsOf("Cars").Distinct().Values("{'Color':$}")` returns `Red,Red,Red`.
- **Where:** `FractalPlatform.Client/Query.cs`, `Distinct` calls `MethodType.Sum`.
- **Workaround:** `Distinct()` of LINQ after `Values`.
- **Wish:** call `MethodType.Distinct`.
- **Fix:** `Distinct` removes repeated results of `Select`, `Values` and similar methods and keeps the order. Before, the call went to `Sum`, and the engine only sorted results. `Count`, `Sum` and `ToStorage` do not use it, `Take` and `Skip` are applied before it.

### 018. A deleted document keeps attributes which the user can not read

- **Status:** fixed, 2026-12-25, `0f7e0a53`
- **Severity:** major
- **Seen in:** test of the platform, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced
- **What happens:** A user without `Read` on `Hidden` deletes a document with `DelDoc`. The attribute `Hidden` stays, and `Count` still counts the document.
- **Where:** `FractalPlatform.Database/Storages/Storage.cs`, `DelDoc` scanned the document with the rights of the user.
- **Workaround:** delete as a user who can read all attributes.
- **Wish:** delete the whole document or reject it.
- **Fix:** the whole document is deleted, with attributes which the user can not read. If the user has no right to write at least one attribute, nothing is deleted and there is no error, as for a denied `Update`. Permissions are checked once before the deletion, so formulas do not see a half of the document.

### 019. A document with an added row is saved with a false error

- **Status:** fixed, before 2026-12-27, suspected `78a4dcdf`
- **Severity:** major
- **Seen in:** InvoiceManager, 2026-12-25, `562f321a`
- **Evidence:** reproduced through the API of Sandbox
- **What happens:** Open the draft `INV-0003` with one row, add a row to `LineItems`, fill all its fields and save the row, then save the invoice. The answer is `ER-1170`, `LineItems\[2]\Description attribute(s) required`, but the invoice has only the rows 0 and 1. The document is saved with the new row and the form is closed, so the user sees an error for a successful save. Without a new row the save has no error.
- **Where:** not found. The error is thrown by `Context.TryRaiseError` from `UserSession.RefreshForm`. Suspected: the save checks a row which is next after the last one.
- **Workaround:** none.
- **Wish:** check only rows which exist, and do not save a document when Validation refuses it.
- **Fix:** reproduced again on `562f321a`, but not on `0bf9578c`. The test `NewDocumentTests.TestAddedRowIsSavedWithoutError` was added in `f4d32326`.

### 020. A script error on every scroll of a page with an own layout

- **Status:** fixed, 2026-12-27, `f4d32326`
- **Severity:** minor
- **Seen in:** Booking, 2026-12-25
- **Evidence:** reproduced in the browser of Sandbox
- **What happens:** Open the first page of Booking and scroll it. The console shows `TypeError: Cannot set properties of null (setting 'value')` for each scroll event. The page works, but real errors are lost among these ones.
- **Where:** `window.onscroll` in `wwwroot/js/script.js`: `document.getElementById('Scroll').value`. The field `Scroll` is on the standard page, an own layout does not have to contain it.
- **Workaround:** `<input type="hidden" id="Scroll" name="Scroll">` in the layout *(not run)*.
- **Wish:** check that the field exists.
- **Fix:** the script checks that the field exists.

## Wishes

### 013. The real error of loading a database is hidden

- **Status:** fixed, 2026-12-27, `f4d32326`
- **Severity:** major
- **Seen in:** all five applications, December 2026
- **Evidence:** reproduced
- **What happens:** One wrong JSON file or a reserved name stops loading of the database. The page shows `ER-1154 Collection with Name = X is not found`, often about a correct collection.
- **Where:** the real text and the path of the file are in `Database.ValidationError` (`FractalPlatform.Database/Engine/Database.cs`).
- **Workaround:** check all files, see the table of errors in the guide.
- **Wish:** show `ValidationError` in this message.
- **Fix:** every request of a collection by its name shows `ER-1237` with the text, the file and the position from `ValidationError`.

### 014. No format for dates in lists

- **Status:** fixed, 2026-12-27, `f4d32326`
- **Severity:** minor
- **Seen in:** TaskTracker, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced
- **What happens:** A date chosen in the calendar is shown in a list as `2026-12-23T00:00:00`.
- **Where:** not found.
- **Workaround:** none.
- **Wish:** a setting `Format` in the UI dimension, or no time for a control `Calendar`.
- **Fix:** a list does not show `T00:00:00` of a date or of a control `Calendar`, other times are shown. A setting `Format` was not added.

### 015. `SelectOne` and `Select` do not convert a boolean to a string

- **Status:** fixed, 2026-12-27, `f4d32326`
- **Severity:** minor
- **Seen in:** Inventory, Booking, 2026-12-25, `1483a4ff`
- **Evidence:** reproduced
- **What happens:** `true` in a document and a `string` property in a class give "Boolean cannot be converted to String". Numbers and dates are converted.
- **Where:** not found.
- **Workaround:** a `bool` property.
- **Wish:** convert it too, or name the attribute and the class in the error.
- **Fix:** a boolean is read as `true` or `false` into a `string` property and into a list of strings.
