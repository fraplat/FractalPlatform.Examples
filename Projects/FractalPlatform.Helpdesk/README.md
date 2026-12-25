# Helpdesk

Support tickets with a conversation. All screens are standard forms.

- **Dashboard**: counters and buttons of the role.
- **Tickets**: list with a search box, the number of a ticket is the number of its document.
- **Ticket**: conversation, agent and status, button for a reply.

Status goes only forward: New, InProgress, Resolved, Closed (StateMachine dimension).

| Role | Can do |
|------|--------|
| Customer | creates tickets, sees and answers own tickets |
| Agent | works with assigned tickets |
| Manager | sees everything, assigns agents |

Who can change a field is in the Security dimension of `Tickets`, which tickets are listed is in `HelpdeskApplication.cs`.

Demo users are in `Database/Users`. Replace their passwords before a real deployment.

# Run

- Open `FractalPlatform_Examples.sln` and build the solution, the project is in the `Projects` folder.
- Local run: set `"AppName"` to `"Helpdesk"` in `FractalPlatform.Sandbox/appsettings.json` and start `FractalPlatform.Sandbox`.
- Fractal Cloud: in `FractalPlatform.Deployment/appsettings.json` set `"AppNames"` to `["Helpdesk"]`, add `"FractalPlatform.Helpdesk.dll"` to `"Assemblies"` and start `FractalPlatform.Deployment`.
