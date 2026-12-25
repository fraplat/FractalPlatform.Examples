# Task Tracker

Personal list of tasks: one collection, two screens, no login.

- **Tasks**: list with priority, due date and status, overdue tasks are highlighted, a task can be marked as done in one click.
- **Task**: form to add and edit a task.

`IsOverdue` is calculated by the Computed dimension, everything else is in `TaskTrackerApplication.cs`.

# Run

- Open `FractalPlatform_Examples.sln` and build the solution, the project is in the `Projects` folder.
- Local run: set `"AppName"` to `"TaskTracker"` in `FractalPlatform.Sandbox/appsettings.json` and start `FractalPlatform.Sandbox`.
- Fractal Cloud: in `FractalPlatform.Deployment/appsettings.json` set `"AppNames"` to `["TaskTracker"]`, add `"FractalPlatform.TaskTracker.dll"` to `"Assemblies"` and start `FractalPlatform.Deployment`.
