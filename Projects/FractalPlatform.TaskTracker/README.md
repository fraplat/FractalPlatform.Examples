# Task Tracker

Personal list of tasks: one collection, no login, no own html.

- **Task Tracker**: list with priority, due date, status and the mark of overdue tasks, button for a new task.
- **Task**: standard form to add, edit and delete a task. A task is closed by its status.

Lists, order, checks and default values are dimensions of `Tasks`. The code opens forms and calculates `IsOverdue`.

# Run

- Open `FractalPlatform_Examples.sln` and build the solution, the project is in the `Projects` folder.
- Local run: set `"AppName"` to `"TaskTracker"` in `FractalPlatform.Sandbox/appsettings.json` and start `FractalPlatform.Sandbox`.
- Fractal Cloud: in `FractalPlatform.Deployment/appsettings.json` set `"AppNames"` to `["TaskTracker"]`, add `"FractalPlatform.TaskTracker.dll"` to `"Assemblies"` and start `FractalPlatform.Deployment`.
