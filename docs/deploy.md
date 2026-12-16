# The deploy tool

Every 71 Degrees app deploys with the same engine (`src/WebCore.Deploy`). An app has a launcher project, `tools/Deploy`, whose `Program.cs` is one line:

```csharp
return await WebCore.Deploy.DeployApp.RunAsync(args);   // or with new DeployExtensions { VerifyChecks = ... } for checks only this app needs
```

and a settings file, `deploy/deploy.json`. Run it from the app's repository root as `dotnet run --project tools/Deploy -- <command>`.

## Commands

| Command | What it does |
|---|---|
| `status <stage\|prod>` | The running build, when it started, and whether anything live (a game, a session) would be interrupted by a restart |
| `stage` / `prod` | `stage` builds (tests first) and deploys to staging; `prod` promotes exactly the build that is on staging. `--wait [minutes]` waits for live sessions to finish, `--interrupt N` deploys over N of them, `--offline-page` shows visitors a "being updated" page meanwhile, `--no-job-pause` leaves the app's background jobs running during the push (see `endpoints.jobPause`), `--whatif` does everything but the upload |
| `quick <stage\|prod>` | Before launch only (`"preLaunch": true`): builds without tests, sends only the files that changed, short check. See "Quick deploys before launch" |
| `rollback <stage\|prod>` | Redeploys the previous build kept on this machine (`--no-job-pause` as for `stage`). With a `previewSlot`, swaps back instead (see "Preview slot") |
| `swap <prod>` | Makes the build on the preview slot live with an Azure slot swap (needs `previewSlot`; see "Preview slot") |
| `verify <stage\|prod>` | A read-only smoke test of a live site: version, configured pages, static pages, version stamps, closed pages, the app's own checks, errors since the deploy. It also runs after every deploy |
| `perf <stage\|prod>` | Times the key pages, checks static-file caching, compares with the previous build. Also runs after every deploy |
| `report prod` | Production telemetry per build (needs a Log Analytics workspace) |
| `notice` / `notice-clear` | A downtime banner (and an optional email) through the app's maintenance endpoint |
| `setting <stage\|prod> Name[=Value]` | Reads or changes one Azure App Setting; a change restarts the site, so it waits for live sessions, reads the value back and verifies |
| `console` | A local page (http://127.0.0.1:5098) with a link for each command, so nothing needs typing |
| `check [--tests-only]` | The tests, a compile of the web projects, the script checks and the code-smell ratchet: what the pre-push hook runs |
| `install-hooks` | Installs that pre-push hook |
| `notes`, `minify`, `build`, `backfill-tags` | Release notes from git, CSS/JS minification, a build without deploying, tagging old deploys |
| `state` | Where this app's deploy state is kept, and the running and previous build it records for each target (offline, changes nothing) |

### The state folder

State (the builds that went out, for promotion, rollback and the quick push; the perf history; the side-file cache) is kept per app in `C:\71Degrees\deploy-state\<App>`.
Set `WEBCORE_DEPLOY_STATE` to use another root folder (on Linux or macOS the default is `~/.local/share/71Degrees/deploy-state`).

It used to be `%LOCALAPPDATA%\<App>Deploy`, and that split in two (2026-12-02): a process started by a packaged (MSIX) app, such as a shell run by the
Claude desktop app, has its AppData writes redirected to `%LOCALAPPDATA%\Packages\<package>\LocalCache\Local`, and inside the package that copy hides the
real one. A deploy from one shell recorded a build the other never saw. AppData is the only place that is redirected, so state now lives outside it.

The first time a version of the tool with this folder runs, it copies everything from the old folders (the real one and each package's redirected copy;
where both hold the same file, the newer one wins) and writes `migrated-from.txt`, which stops it from ever copying again. The old folders are left as they
were and can be deleted by hand once `state` shows the right builds. Run that first copy from a shell outside the Claude app (Windows Terminal, the
PowerShell tool), because inside the package the real folder's newer files are hidden. Recorded zip paths are looked up in the state folder by file name,
so the old absolute paths in `state.json` still find their zips.

A production deploy is a release: it is tagged `release-yyyy-MM-dd-HHmm` in git, which groups the release notes. An app with only a `stage` target (a test site and no production yet) has its staging deploys tagged instead. A staging build that never answers is replaced by the one that was running; production is never changed without a person.

## deploy/deploy.json

Only `app`, `webProject` and `targets` are required. Comments and trailing commas are allowed.

```jsonc
{
  "app": "Harbor",                          // names the state folder
  "webProject": "src/Harbor.Web",           // published; release-notes.json is written beside it
  "runtime": "win-x86",
  "tests": [ "tests/Harbor.Core.Tests" ],   // default: every folder under tests/ with a project
  "changedTests": "dotnet run --project tools/CodeQuality/src/Quality -- quick --since origin/master --no-smells --no-open",   // optional: the push check runs just the tests about the change
  "buildRunsAllTests": true,                // optional: a build still runs every project in "tests" (for an app with no nightly or background run)
  "compile": [ "src/Harbor.Web", "src/Harbor.Worker" ],   // default: the web project
  "scriptTypeCheck": "npx --no-install tsc -p src/Harbor.Web/tsconfig.json",
  "scriptLint": "npx --no-install eslint src/Harbor.Web/wwwroot/js",
  "indexNow": { "appSettings": "src/Harbor.Web/appsettings.json", "key": "Seo:IndexNowKey" },
  "endpoints": { "version": "/version", "health": "/healthz", "status": "/api/admin/status", "maintenance": "/api/admin/maintenance" },
  "targets": {
    "prod":  { "app": "harbor", "group": "rg-harbor", "url": "https://www.harbor.example", "keyEnv": "HARBOR_IMPORT_KEY", "workspace": "<log analytics workspace id>" },
    "stage": { "app": "harbor-stage", "group": "rg-harbor", "url": "https://staging.harbor.example", "keyEnv": "HARBOR_IMPORT_KEY" }
  },
  "perfPages": [ "/", "/healthz" ],
  "alertQuiet": { "targets": [ "prod" ], "rules": [ "alert-harbor-prod-down" ], "quietMinutes": 25, "settleMinutes": 11 },   // optional: no "site is down" email for a restart the tool caused
  "liveSessions": true,                     // false for an app with nothing live: no status endpoint needed, deploys never wait
  "preLaunch": true,                        // true while the app has no real users: allows the quick command; turn it off to go live
  "sideFiles": [ "libonnxruntime.so" ],     // optional: native files that never change, kept out of the zip (see below)
  "verify": {
    "pages": [ { "path": "/", "name": "home page", "contains": [ "Harbor" ] }, { "path": "/about" } ],
    "staticPages": [ "/", "/terms", "/privacy" ],       // must render with no live connection
    "interactivePages": [ "/app" ],                     // must still render for one
    "closedPages": [ "/admin/users" ],                  // a logged-out visitor is redirected or asked to log in
    "webSocketPath": "/api/connection-test/ws"
  },
  "consoleActions": [                                   // extra buttons; {target} and {live} are filled in per target
    { "id": "{target}-flag-on", "group": "Flags", "label": "Turn the flag on for {target}", "args": [ "setting", "{target}", "Feature__Flag=On" ], "confirm": "Turn the flag on for {live}?", "targets": [ "stage", "prod" ] }
  ]
}
```

The console page can only ask for a button by its id, so what a browser tab can make the machine run is exactly the buttons listed here and the standard ones. Nothing is typed into it.

## What the app must provide

- `GET /version` returning `{ "version": "..." }` (the build's commit), and `GET /healthz`. Optionally `startedAt`, and `off`: a list of features the site
  switched off because their configuration is missing (`["emailed codes: set Email:AzureConnectionString and Email:FromEmail"]`); `verify` warns once per entry.
- Optionally `GET /api/admin/status` (API-key protected) returning `{ version, environment, startedAt, games: [ { sessionCode, quizTitle, phase, players, isTest } ] }` so deploys never restart a server with people in a live session; an app with nothing live returns an empty list.
  `WebCore.Operations.ServerStatus` is that shape. Without the endpoint, deploys need `--no-status-check`.
- Optionally the maintenance endpoint for `notice`.
- Optionally the job-pause endpoint named by `endpoints.jobPause` (empty by default, so the step is skipped): a POST with `{ "minutes": n }` pauses every pausable background job and is idempotent, and a DELETE resumes them. Both are key-gated like the other admin endpoints. The deploy pauses the jobs before the upload so a one-core host is quieter, and resumes them once the new build answers; the app should lift the pause by itself after `minutes` so a deploy that dies never leaves jobs off. `--no-job-pause` skips it for one run.
- The API key in the environment variable each target's `keyEnv` names (user scope on Windows).

## Quick deploys before launch

`deploy quick <stage|prod>` is for an app with no real users yet (`"preLaunch": true`; it refuses otherwise). It skips what a deploy does for a live site: the tests at deploy time (the pre-push hook already ran them), the host-load wait, perf and the full verify. It builds the current commit (for prod too, not the staging build) and sends only the files that changed since the build the target runs, overlaid through Kudu's zip API, then restarts the app.
Every case that is not safe falls back to the normal whole-zip push: no recorded build for the target, the recorded zip gone from disk, the live version not the recorded one, a file the new build removes (a changed-files push never deletes), a failed changed-files push or restart, or a build that does not answer after it. Rollback and promotion are unchanged, because the whole zip is still built and recorded.
The end is a short check of `/healthz` and `/` (both must be 200). A failed check exits with code 8; the full check is `deploy verify <target>`. Turning `"preLaunch"` off is how an app goes live, after which `quick` is refused.

## Preview slot

A target may set `"previewSlot": "preview"` (an Azure deployment slot of the same app: the app `harbor` has the slot `preview`). Then:

- `prod` uploads the build to that slot instead of the live site. Its address is `https://harbor-preview.azurewebsites.net`, and the deploy prints it. Look it over there, side by side with the live site.
- `swap prod` makes the slot's build live (an Azure slot swap), reads the new build back, and records it. The build that was live moves into the slot.
- `rollback prod` swaps back while the slot still holds the previous live build; otherwise it says why and stops. `--no-slot` on any of these (or on `prod`) goes straight to the live site, as before, and now also needs `--live`.
- `status prod` also prints one line for the slot.
- Every deploy, swap and rollback on such a target first prints a banner naming the site it touches: `=== PREVIEW SLOT (preview) - the live site is untouched: ... ===` or `=== LIVE SITE: ... ===`.
- `swap`, `rollback` and `--no-slot` change the live site, so they refuse unless `--live` is given. Add `--live` only on the owner's word. A slot upload needs no flag.
- A slot that does not answer has no games on it, so a deploy to it does not wait for a quiet site.

The slot's deploys are recorded under the name `prod-preview`, so a slot upload makes no release tag, no IndexNow submission and no change to the uptime-alert quiet window; those happen on `swap`. App Settings marked as deployment slot settings in Azure stay with their slot through a swap: that is how an app keeps its background jobs off on the preview slot while the live site runs them.

## Native files kept out of the zip

`sideFiles` names files in the publish output that never change between builds (a 33 MB `libonnxruntime.so`). They are taken out of the zip and uploaded once, through Kudu, to `/home/site/native/<first 16 hex of their SHA-256>/`; the build carries a small `side-files.json` that tells the app where to load them from. A file is uploaded only when that exact file is not already there, and hash folders are never deleted, so rollback to an older build still finds its own copy. The app must call `WebCore.Operations.SideLoadedNativeFiles.Enable()` at startup, before the library is first used. The first deploy after turning this on removes the old copy from `site/wwwroot`, which would otherwise be found first. A failed upload stops the deploy with exit code 7.

## Changing the engine

Work in the WebCore repository, keep it app-agnostic (anything specific to one app belongs in its `deploy.json` or its launcher's extensions), keep the wire formats deployed apps already use unchanged, and move each app's submodule pointer when it is ready for the change.

## Quieting the "site is down" alert during a deploy

A deploy restarts the site on purpose, which trips the uptime alert and emails the owner. With `alertQuiet` in `deploy.json`, `stage`/`prod`, `rollback` and `setting` create an Azure Monitor **alert processing rule** (`<App>-deploy-quiet`, scoped to the target's
resource group and the alert rules you name) that mutes those alerts' notifications for `quietMinutes`. Once the new build is steady the window is cut to `settleMinutes` (long enough for the availability checks that failed during the restart
to leave the alert's evaluation window); if the deploy fails the rule is removed at once so a real outage alerts. The window always ends by itself, so a tool that dies halfway cannot leave monitoring off. `alerts quiet|resume <target>` does it by hand.
It needs `az login` with permission to write alert processing rules, and it is off until the setting exists. Alerts about a real outage during the quiet window are muted too, which is why the window is short.
