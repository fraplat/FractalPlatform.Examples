# AGENTS.md

Rules for AI agents that create or change applications in this repository.
Recipes, examples and a table of errors are in [Docs/ProjectGuide.md](Docs/ProjectGuide.md). Read it before you create a new application.

## Where things are

| Path | What it is |
|------|------------|
| `Projects/FractalPlatform.<App>/` | One application per project. New applications go here |
| `FractalPlatform.Examples/Applications/` | Small examples, all in one assembly |
| `Bin/` | Compiled platform. Read only |
| `FractalPlatform.Sandbox/` | Runs one application locally in WinForms |
| `FractalPlatform.Deployment/` | Uploads applications to a server. Never start it unless the user asks |

The source code of the platform is in another repository, `FractalPlatform`. When it is checked out next to this one, its reference documents are in `../FractalPlatform/src/FractalPlatform.Client.WebApp/Applications/Vibe/Docs/2. Spec/`:
`Core/DQL.md` (query language), `Dimensions/<Name>.md`, `Features/<Name>.md`.
Do not change the platform when the task is an application.

## Workflow for a new application

1. Read the prompt. Write down screens, collections, roles, statuses.
2. Look at the closest reference project (list in the guide) and copy its structure.
3. Create the files: documents, dimensions, layouts, then C#.
4. Go through the checklist below.
5. Build: `dotnet build Projects/FractalPlatform.<App>`.
6. Add the project to `FractalPlatform_Examples.sln` (solution folder `Projects`) and its dll to `Assemblies` in `FractalPlatform.Sandbox/appsettings.json`.
7. Write `README.md`: screens, roles, how to run, what is not done.
8. Report what was checked and what was not. A successful build does not check the database, layouts and dimensions: they are loaded only when the application starts.

Run and debug the application only when the user wants it at this stage.

## Hard rules

Breaking any of these gives an error that is hard to understand or shows up only at run time.

1. **Names.** Namespace `FractalPlatform.<App>`, class `<App>Application`, assembly `FractalPlatform.<App>.dll`.
2. **Documents** are `Database/<Collection>/Document/0000000001.json`, numbered from 1. `FirstDocOf` reads exactly the document with ID 1.
3. **Dimensions** are `Database/<Collection>/<Dimension>/Document/0000000000.json`: one document with ID 0.
4. **Reserved names.** A document attribute can not have the name of a setting of a dimension used by the same collection. With Validation you can not have an attribute `Type`, with Enum `Items`, with Wizard `Page`. The full table is in the guide. The error on the screen is a misleading "Collection with Name = X is not found".
5. **Forbidden text in .cs files.** Deployment rejects a source file that contains any of these, even in a comment or inside another word:
   `System.Net`, `System.IO`, `Directory.`, `File.`, `StreamReader`, `Type.GetType`, `CreateInstance`, `Diagnostics`, `Threading`, `Reflection`, `Activator`, `DllImport`, `ComponentModel`, `unsafe`.
   Use `REST` for HTTP and `ReadFileText`, `WriteFileBytes` and similar methods of the application for files. The C# `lock` statement needs a forbidden assembly too.
6. **Escape user text.** `@X.Value` and `@X.TextBox` print values as is. Pass every text entered by a user through an `Html()` helper before it goes to a list or a details page.
7. **Quotes in edit forms.** `<input @X.TextBox>` cuts a value at the first `"`. For free text use `<textarea rows="1" @X.RichTextBox>@X.Value</textarea>`.
8. **Check access in every handler.** Hiding a button is not enough. Check the role and the owner of the document again in the method that changes data.
9. **StateMachine allows one `To` per `From`.** For branching statuses (Paid to Completed or Cancelled) use a transition method in C#.
10. **Do not use Payment and TextMessages dimensions.** Put external calls to `Integrations.cs` and call them through `REST`.
11. **No secrets in the repository.** Keys are empty in the `Config` collection, seed users have demo passwords only.

## Code style

- Code, comments, file names and texts of the user interface are in English, unless the prompt asks for another language of the interface.
- A method declaration or call with more than one parameter has each parameter on its own line. Short calls in the existing style of a file may stay on one line.
- Comments explain why, not what.
- One application is one `<App>Application.cs`. Add another file only for a separate concern (`Integrations.cs`, `ExcelReport.cs`).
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
- [ ] User text is escaped, handlers check access.
- [ ] Renaming or deleting an entity keeps documents which refer to it consistent.
