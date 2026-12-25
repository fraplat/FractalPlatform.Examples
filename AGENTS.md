# AGENTS.md

Rules for AI agents that create or change applications in this repository.
Recipes, examples and a table of errors are in [Docs/ProjectGuide.md](Docs/ProjectGuide.md). Read it before you create a new application.
How to run an application and test it through the REST API is in [Docs/Sandbox.md](Docs/Sandbox.md).

## Where things are

| Path | What it is |
|------|------------|
| `Projects/FractalPlatform.<App>/` | One application per project. New applications go here |
| `FractalPlatform.Examples/Applications/` | Small examples, all in one assembly |
| `Bin/` | Compiled platform. Read only |
| `FractalPlatform.Sandbox/` | Runs one application locally, as WinForms, web pages or without interface, with a REST API for tests of forms and pages (`InterfaceType` in `appsettings.json`) |
| `FractalPlatform.Deployment/` | Uploads applications to a server. Never start it unless the user asks |

The source code of the platform is in another repository, `FractalPlatform`. When it is checked out next to this one, its reference documents are in `../FractalPlatform/src/FractalPlatform.Client.WebApp/Applications/Vibe/Docs/2. Spec/`:
`Core/DQL.md` (query language), `Dimensions/<Name>.md`, `Features/<Name>.md`.
Do not change the platform when the task is an application.

## Workflow for a new application

1. Read the prompt. Write down screens, collections, roles, statuses.
2. Split the logic: rules (access, validation, calculated values, lists) go to dimensions, actions go to C#. See "Aspects first" in the guide.
3. Look at the closest reference project (list in the guide) and copy its structure.
4. Create the files: documents, dimensions, layouts, then C#.
5. Go through the checklist below.
6. Build: `dotnet build Projects/FractalPlatform.<App>`.
7. Add the project to `FractalPlatform_Examples.sln` (solution folder `Projects`) and its dll to `Assemblies` in `FractalPlatform.Sandbox/appsettings.json`.
8. Write `README.md`: screens, roles, how to run, what is not done.
9. Report what was checked and what was not. Name new entries in the list of platform issues (rule 15). A successful build does not check the database, layouts and dimensions: they are loaded only when the application starts.

Run and debug the application only when the user wants it at this stage. Follow [Strategy](Docs/Sandbox.md#strategy):

- Debug logic and standard forms in `--InterfaceType=None`. Without own layouts it is enough, do not start `Web`.
- Own layouts: when the logic works, start `--InterfaceType=Web --Api=true` once and check pages with the width 1280 and 390. Read `/browser/layout` first, take screenshots when it has no problems.
- Run a whole scenario by one command, not a command for each request.
- Rebuild only after a change of C#. Data and dimensions need `{"resetDatabase":true}`, layouts need `/browser/reload`. Stop Sandbox before a build.

## Hard rules

Breaking any of these gives an error that is hard to understand or shows up only at run time.

1. **Names.** Namespace `FractalPlatform.<App>`, class `<App>Application`, assembly `FractalPlatform.<App>.dll`.
2. **Documents** are `Database/<Collection>/Document/0000000001.json`, numbered from 1. `FirstDocOf` reads exactly the document with ID 1.
3. **Dimensions** are `Database/<Collection>/<Dimension>/Document/0000000000.json`: one document with ID 0.
4. **Reserved names.** A document attribute can not have the name of a setting of a dimension used by the same collection. With Validation you can not have an attribute `Type`, with Enum `Items`, with Wizard `Page`. The full table is in the guide. The error on the screen is a misleading "Collection with Name = X is not found".
5. **Forbidden text in .cs files.** Deployment rejects a source file that contains any of these, even in a comment or inside another word:
   `System.Net`, `System.IO`, `Directory.`, `File.`, `StreamReader`, `Type.GetType`, `CreateInstance`, `Diagnostics`, `Threading`, `Reflection`, `Activator`, `DllImport`, `ComponentModel`, `unsafe`.
   Use `REST` for HTTP and `ReadFileText`, `WriteFileBytes` and similar methods of the application for files. The C# `lock` statement needs a forbidden assembly too.
6. **User text is printed as is** by standard forms and by `@X.Value`. Reject `<` and `"` in every edit box with a Validation formula (`@NoTagsOrQuotes` in the guide): a quote cuts the value and the next save loses the rest. Text which has to allow it goes through an `Html()` helper before it is shown on an own page.
7. **Quotes in edit forms.** `<input @X.TextBox>` cuts a value at the first `"`. For free text use `<textarea rows="1" @X.RichTextBox>@X.Value</textarea>`.
8. **Access is a Security dimension.** Hide buttons and fields by role with it, not with C# conditions: a forged click on a hidden attribute is rejected. Roles are the array `Roles` in `Users`. Check in C# what Security does not cover: whose document is opened, and pages built in code without their own Security. Deny `Read` and `Write` together for secret data, and never update from C# an attribute which the user can not read: it breaks the collection for everybody.
9. **StateMachine allows one `To` per `From`.** For branching statuses (Paid to Completed or Cancelled) use an Enum with a formula which returns only allowed statuses.
10. **Do not use Payment and TextMessages dimensions.** Put external calls to `Integrations.cs` and call them through `REST`.
11. **No secrets in the repository.** Keys are empty in the `Config` collection, seed users have demo passwords only.
12. **Standard form first.** Write own html only for pages which visitors see all the time or when the prompt asks for a design. Administration, settings and dictionaries use a form without a layout. Create documents with `CreateNewDocFor("X", "X").SetDocument(...)`, not with a copy of the entity `NewX` and its dimensions.
13. **`Change` updates other documents only.** An update of the document which is being saved is lost without an error.
14. **Formulas read the stored document, not `info.Collection`**, take an ID from a query before the next query, never refresh a list with `NeedReloadData`. Otherwise a user can see data of another one. See "What formulas see" in the guide.
15. **Suspected bugs of the platform are written down.** When the platform itself loses or leaks data, fails or gives a misleading error, add an entry to [Docs/PlatformIssues.md](Docs/PlatformIssues.md) in the format of that file, or add the application to an existing entry. Make a workaround in the application, do not change the platform, and name the new entries in the report.

## Code style

- Code, comments, file names and texts of the user interface are in English, unless the prompt asks for another language of the interface.
- A method declaration or call with more than one parameter has each parameter on its own line. Short calls in the existing style of a file may stay on one line.
- Comments explain why, not what.
- One application is one `<App>Application.cs`. Add another file only for a separate concern (`Integrations.cs`).
- Follow the style of the file you edit, do not reformat code which is not related to the task.
- Parse and format numbers and dates with `CultureInfo.InvariantCulture`.

## Checklist before the build

- [ ] Every JSON file is valid, IDs of documents and dimensions follow rules 2 and 3.
- [ ] No reserved names (rule 4), no forbidden text (rule 5).
- [ ] Every `Layout` in UI and Wizard dimensions has a file in `Layouts/`.
- [ ] Every `@Name.Value` in a layout exists in the page object or in the document.
- [ ] Every clickable attribute has a case in `OnEventDimension`.
- [ ] Every `@Formula` of Computed and Validation has a case in `OnComputedDimension`, every Enum formula has a case in `OnEnumDimension`.
- [ ] Every `?tag=` in the navigation has a case in `OnStart`.
- [ ] Every value of an Enum in seed documents is one of its items.
- [ ] Every text field has `@NoTagsOrQuotes` or is escaped.
- [ ] Buttons and fields limited by role are in Security, users have `Roles`, opening a document checks its owner.
- [ ] Names of roles, `System` and `Guest` can not be registered.
- [ ] Renaming or deleting an entity keeps documents which refer to it consistent.
- [ ] Incidents which look like bugs of the platform are in the list of platform issues (rule 15).
