# How to deploy and control an application on a server

The server (`FractalPlatform.Client.WebApp`) has the same REST API as Sandbox. An agent deploys an application, reads its forms as JSON, raises events, takes screenshots of real pages.

It is plain HTTP with JSON, no client or MCP library is needed.

Requests, answers, events and recipes are the same, they are described in [Sandbox.md](Sandbox.md). This guide has only what is different on a server. Debug an application in Sandbox first: it is faster and does not touch real data.

- [Rules](#rules)
- [Quick start](#quick-start)
- [Key](#key)
- [Deployment](#deployment)
- [Differences from Sandbox](#differences-from-sandbox)
- [Browser](#browser)
- [Errors and their causes](#errors-and-their-causes)
- [Settings of the server](#settings-of-the-server)

## Rules

- **Deploy or change data on a server only when the user asked for it** and named the server and the application.
- **The database is real.** Every `save`, `deleteRow` or click changes documents which users see. There is no copy and no undo. Emails, payments and messages are sent.
- **`recreateDatabase=true` deletes all documents of users.** Send it only when the user directly asked to replace the data.
- **Do not print the key** and do not write it to files of the repository, to an address or to a report.

## Quick start

```bash
U=https://fraplat.com/mars/TaskTracker/AgentApi
H="DeploymentKey: $DEPLOYMENT_KEY"
get()  { curl -s -L -H "$H" "$U$1"; }
post() { curl -s -H "$H" -H "Content-Type: application/json" -d "$2" "$U$1"; }

get /                                      # help with all endpoints
post /start '{}'                           # a new guest
get /form
post /event '{"event":"click","control":"NewTask"}'
get "/browser/screenshot?width=390" > page.png
post /stop '{}'                            # closes sessions of the API, not the application
```

The address is `<server>/<App>/AgentApi/<endpoint>`. When the application has its own domain, it is `https://<app>.<domain>/AgentApi/<endpoint>`.

Always call `POST /stop` at the end: it closes the browser and sessions. They are also closed after 30 minutes without requests (`SessionTimeoutMinutes`).

## Key

Every request, also `GET /`, needs the header `DeploymentKey` with the deployment key of the account which owns the application. It is the same key which `FractalPlatform.Deployment` uses.

- The key is accepted only in the header, not in the address and not in the body.
- Sandbox does not check the key, so the header can be sent there or not. The same script works with both, only the address is different.
- Whoever has the key can read the whole database and act as any user who can sign in. Treat it as a password of an administrator.
- Applications of the platform itself (FractalPortal, FractalStudio, FractalStudioSource, Vibe, VibeTrainer, Movies, Test) are not available.

## Deployment

`POST /deploy` takes a multipart form. The name of each file in the form is a part of the application, send only parts which are changed:

| Part | File |
|------|------|
| `Databases` | Zip with the content of `Database/` (folders of collections are in the root of the zip) |
| `Files` | Zip with the content of `Files/` |
| `Layouts` | Zip with the content of `Layouts/` |
| `Sources` | Zip with `.cs` files only, the server builds them. Rule 5 of [AGENTS.md](../AGENTS.md) is checked here |
| `Assembly` | The built `FractalPlatform.<App>.dll`. The account needs a permission for it (`IsDirectAssemblyDeploymentAllowed`), send it instead of `Sources` |

`?recreateDatabase=true` replaces all data. By default documents on the server stay.

```bash
P=Projects/FractalPlatform.TaskTracker
python - "$P" <<'EOF'
import sys, os, zipfile
root = sys.argv[1]
def pack(name, folder, only_cs=False):
    with zipfile.ZipFile(name, "w", zipfile.ZIP_DEFLATED) as z:
        for path, dirs, files in os.walk(folder):
            dirs[:] = [d for d in dirs if d not in ("bin", "obj")]
            for f in files:
                if not only_cs or f.endswith(".cs"):
                    full = os.path.join(path, f)
                    z.write(full, os.path.relpath(full, folder))
pack("database.zip", os.path.join(root, "Database"))
pack("sources.zip", root, True)
EOF
curl -s -H "$H" -F "Databases=@database.zip" -F "Sources=@sources.zip" "$U/deploy"
rm database.zip sources.zip
```

```json
{ "ok": true, "application": "TaskTracker", "deployed": ["Databases", "Sources"] }
```

- Parts are always deployed in the order of the table, it does not depend on the order in the form.
- After an error the rest is not deployed: `deployed` has parts which are already on the server, `error.message` has the reason or the log of the build.
- The application may be new, then it does not need to exist on the server.
- A deployment closes all sessions of the application, also of its users. Call `POST /start` after it.
- `Sources` are built by a separate service of the server, it takes up to 30 seconds.

`GET <server>/<App>/DownloadFile?fileType=Database` (`Files`, `Layouts`, `Code`) with the same header returns a zip from the server. Make a copy of the database this way before `recreateDatabase=true`.

### Check after a deployment

1. `POST /start`, then `GET /form`: the expected form is active, `ok` is `true`.
2. `GET /database`: collections and numbers of documents are as before, or as in the project when the database was replaced.
3. `GET /browser/layout?width=1280` and `width=390` for pages with an own layout.
4. `GET /logs` after main actions.
5. `POST /stop`.

Open and read forms. Do not save test documents unless the user agreed; delete them afterwards.

## Differences from Sandbox

| | Sandbox | Server |
|---|---------|--------|
| Address | `http://127.0.0.1:8123/form` | `https://<server>/<App>/AgentApi/form` |
| `DeploymentKey` | not checked, can be absent | required |
| Database | a temporary copy | the real one |
| `POST /start` with `resetDatabase` | takes a fresh copy | refused with 400 |
| `POST /deploy` | refused with 400: build the project and start Sandbox again | deploys parts of the application |
| `POST /stop` | ends the process | closes sessions and the browser of the API, users do not notice it |
| The session `main` | opened at the start | opened by the first request which needs it |
| Several sessions with the browser | no | yes. The browser always shows `main`, others work without it |
| `GET /logs`, `GET /profile` | everything since the start | only what happened during actions of the API. Events of other users in the same moment can get there too |
| `filesPath` in `GET /context` | folder | `null` |
| `server.renderMs` in `GET /browser/profile` | time of html | absent, it is a part of `server.ms` |

A password of the application (`AppPasswords` of the project) works as for visitors: the first form asks for it.

An error on a page closes the session of the visitor, it is the same for all users of the server. The next request opens a new guest.

## Browser

`/browser/*` work as described in [Sandbox.md](Sandbox.md#browser). The server starts its own Chrome or Edge without a window by the first such request, it takes about a second.

After the browser is started, `POST /start` and `POST /event` of the session `main` also open the page. Until then they work without it and are faster, so check logic first and pages later.

After `POST /deploy` call `POST /start` or `POST /browser/reload`, otherwise a screenshot shows the previous page.

## Errors and their causes

An error of the API is JSON: `{"ok":false,"error":{"code":"...","message":"..."}}`.

| Status and code | Cause |
|-----------------|-------|
| 401 `Unauthorized` | There is no header `DeploymentKey` |
| 403 `ER-1210` | Wrong key |
| 403 `ER-1206`, `ER-1207` | The application does not belong to a project or an account. The user has to add it in FractalPortal |
| 403 `Forbidden` | An application of the platform, or the address is blocked by the firewall |
| 404 `NotFound` | The application is not deployed, or the API is turned off on this server |
| 404 without JSON | The server has an old version without this API |
| 400 `DeploymentFailed` | A part is refused, the reason is in the message |
| 400 `There is no browser on the server` | Chrome, Edge or Chromium is not installed. All other requests work |
| 429 `TooManyBrowsers` | Browsers of other applications are open. Call `/stop` for them or wait |
| 503 `BrowserClosed` | The browser was closed or failed. Repeat the request |
| `ER-1280`, the answer can be html | The process of an isolated application was stopped. Repeat the request |
| 400, 500 | The same as in [Sandbox.md](Sandbox.md#errors-and-their-causes) |

## Settings of the server

`AgentApi` in `appsettings.json` of `FractalPlatform.Client.WebApp`, for the administrator:

| Setting | Default | Meaning |
|---------|---------|---------|
| `IsEnabled` | `true` | `false` turns the API off, also `POST /deploy`. `UploadFile` works as before |
| `BaseUrl` | empty | Address which the browser of the server opens. Set it when the server can not reach itself by its public address, for example `http://localhost:5000` |
| `BrowserPath` | empty | Path to Chrome, Edge or Chromium. Empty searches usual folders |
| `BrowserArguments` | empty | Additional arguments separated by spaces |
| `MaxBrowsers` | `3` | Browsers which are open at the same time, one for an application |
