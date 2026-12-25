# Helpdesk

Support tickets with a conversation.

- **Dashboard**: counters and tickets without an agent.
- **Tickets**: list with a filter by status.
- **Ticket**: conversation, agent and status.

Status goes only forward: New, InProgress, Resolved, Closed.

| Role | Can do |
|------|--------|
| Customer | creates tickets, sees and answers own tickets |
| Agent | works with assigned tickets |
| Manager | sees everything, assigns agents, has the dashboard |

Demo users are in `Database/Users`. Replace their passwords before a real deployment.

# Run

- Open `FractalPlatform_Examples.sln` and build the solution, the project is in the `Projects` folder.
- Local run: set `"AppName"` to `"Helpdesk"` in `FractalPlatform.Sandbox/appsettings.json` and start `FractalPlatform.Sandbox`.
- Fractal Cloud: in `FractalPlatform.Deployment/appsettings.json` set `"AppNames"` to `["Helpdesk"]`, add `"FractalPlatform.Helpdesk.dll"` to `"Assemblies"` and start `FractalPlatform.Deployment`.
