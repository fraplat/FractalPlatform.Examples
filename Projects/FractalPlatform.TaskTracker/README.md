# Task Tracker

Personal list of tasks: one collection, two screens, no login.

- **Tasks**: list with priority, due date and status, overdue tasks are highlighted, a task can be marked as done in one click.
- **Task**: form to add and edit a task.

`IsOverdue` is calculated by the Computed dimension, everything else is in `TaskTrackerApplication.cs`.

# Run

- Open `FractalPlatform_Examples.sln`, the project is in the `Projects` folder.
- Local run: set `"AppName"` to `"TaskTracker"` in `FractalPlatform.Sandbox/appsettings.json` and start `FractalPlatform.Sandbox`.
- Fractal Cloud: set `"AppNames"` to `["TaskTracker"]` in `FractalPlatform.Deployment/appsettings.json` and start `FractalPlatform.Deployment`.
