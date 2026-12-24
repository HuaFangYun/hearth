# Installation and hosting

This page is for whoever installs and runs Hearth. For a first look, [Getting started](Getting-Started.md) is enough.

## Which host to run

Hearth has one shared interface (`src/Hearth.UI`) and several hosts:

| Host | Project | Use it for | Reachable from a phone? | Local tools* |
|---|---|---|---|---|
| **Web** (Blazor Server) | `src/Hearth.Web` | Background service, Docker, home server. **Recommended.** | Yes | With `AllowLocalProcesses` |
| **Desktop** (Photino window) | `src/Hearth.Desktop` | A native window on Linux, Windows or macOS | No | Yes |
| **MAUI app** | `src/Hearth.App` | Native iOS, Android, Windows, macOS | — | Desktop platforms only |

\* *Local tools* = the bot browser, desktop control, Python and shell, code sessions, other agents, local (stdio) MCP
servers, folder triggers, linked folders.

The web host is the one that runs routines around the clock, receives webhooks from other machines, serves the phone
app and the API. Most installs should use it, as a service or in Docker.

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download) (not needed for Docker or the
  [downloaded desktop app](https://github.com/finepointcgi/hearth/releases/latest)).
- A model server, local or cloud. See [Model servers](Admin-Model-Servers.md).
- Optional: Docker Desktop (sandboxes, voice, Signal, ntfy), Node.js (`npx`-based MCP servers), Python 3 (the Python
  tool).
- Linux desktop host: WebKitGTK — `sudo apt install libwebkit2gtk-4.1-0` (Fedora: `webkit2gtk4.1`).

## Run it once (to try)

```bash
dotnet run --project src/Hearth.Web          # http://localhost:5291
dotnet run --project src/Hearth.Desktop      # native window
```

To enable local tools when running the web host by hand:

```bash
dotnet run --project src/Hearth.Web -- --Hearth:AllowLocalProcesses=true
```

## Background service (always on)

Keeps Hearth running after you close the terminal, starts at login, and restarts it if it crashes. The scripts
publish a release build to an app folder and register it with the OS.

```bash
scripts/install-service-macos.sh                 # macOS LaunchAgent
scripts/install-service-linux.sh                 # systemd user unit
```

```powershell
.\scripts\install-service-windows.ps1            # Windows logon task
```

| | macOS | Linux | Windows |
|---|---|---|---|
| Installs to | `~/.hearth/app` | `~/.hearth/app` | `%LOCALAPPDATA%\Hearth-app` |
| Registered as | LaunchAgent `com.hearth.web` | `~/.config/systemd/user/hearth.service` | Scheduled task `Hearth` |
| Logs | `~/Library/Logs/Hearth/hearth.log` | `journalctl --user -u hearth` | Task Scheduler history |
| Remove | `--uninstall` | `--uninstall` | `-Uninstall` |
| Preview | `--dry-run` | `--dry-run` | — |

Options (environment variables for macOS/Linux, parameters for Windows):

| Option | Default | Meaning |
|---|---|---|
| `HEARTH_PORT` / `-Port` | `5290` | Port to listen on |
| `HEARTH_PASSWORD` / `-Password` | none | Require a sign-in. **Also makes Hearth listen on your network** (0.0.0.0); without it, only this computer can connect (127.0.0.1). |
| `HEARTH_LOCAL_TOOLS=0` / `-NoLocalTools` | on | Turn off local tools (Python, browser, stdio MCP…) |

Example: reachable from other devices, with a password:

```bash
HEARTH_PASSWORD=pick-one HEARTH_PORT=5290 scripts/install-service-macos.sh
```

**To update** after pulling new code, run the same install script again. Your data is not touched by install, update
or uninstall.

### Windows service (servers)

The logon task above runs as you, once you sign in. On a server, install a Windows service instead: it starts with the
computer, before anyone signs in. In PowerShell opened with **Run as administrator**:

```powershell
.\scripts\install-service-windows.ps1 -Service -DryRun          # show the steps, change nothing
.\scripts\install-service-windows.ps1 -Service -Password (Read-Host "Hearth password") -OpenFirewall
.\scripts\install-service-windows.ps1 -Service                  # update, keeping its settings
.\scripts\install-service-windows.ps1 -Service -Uninstall       # remove; the data stays
```

| | |
|---|---|
| Runs as | `NT SERVICE\Hearth`, a low-privilege account Windows manages. It restarts after a failure. |
| App | `C:\Program Files\Hearth Server` |
| Data | `C:\ProgramData\Hearth\data` |
| Settings | `C:\ProgramData\Hearth\server.json`, readable only by the service and administrators. Restart the service after a change. |
| Logs | Event Viewer → **Windows Logs → Application**, source **Hearth** |

- `-OpenFirewall` lets other computers reach the port. Without `-Password`, only the server itself can connect.
- The service asks for the password on the server's own screen too, as several people may sign in to a server.
- It has no desktop, so bots can't use Outlook (classic), the screen or the microphone. Use the logon task or the
  desktop app for those.
- It starts with empty data. Bring yours over with [Backup and restore](Admin-Backup-and-Restore.md), then remove the
  logon task: two copies with the same data run every routine twice.
- The port has no encryption of its own. For HTTPS, put a reverse proxy in front (see
  [Behind a reverse proxy](Admin-Security-and-Permissions.md#behind-a-reverse-proxy)).

## Docker

The easiest way to run Hearth on a server or NAS, next to your models.

```bash
HEARTH_PASSWORD=pick-one docker compose up -d     # → http://<server>:8080
```

- The image includes Chromium (bot browser) and Python (Code ability), and has local tools turned on.
- Data lives in the `hearth-data` volume, mounted at `/data` (`HEARTH_DATA_DIR=/data`).
- Set `TZ` (e.g. `TZ=Europe/London`) so routine times are right.
- Model servers on the Docker host are reachable at `http://host.docker.internal:<port>`, e.g.
  `http://host.docker.internal:11434` for Ollama.
- `shm_size: 1gb` is set because Chromium needs more shared memory than Docker's default.
- Desktop control (computer use on the host's screen) isn't available inside a container.

Optional companion services in the same `docker-compose.yml`, enabled with profiles:

| Profile | Service | Use |
|---|---|---|
| `voice` | speaches (speech-to-text), kokoro (text-to-speech) | Local voices: `http://speaches:8000`, `http://kokoro:8880` |
| `signal` | signal-cli-rest-api on `127.0.0.1:8081` | [Signal](Chat-Apps.md#signal) |
| `ntfy` | ntfy on port 8082 | Private [phone notifications](Phone-and-Notifications.md#phone-notifications-ntfy) |

```bash
docker compose --profile voice --profile ntfy up -d
```

Other settings from the [configuration reference](#configuration-reference) go in a file named `hearth.env` next to
`docker-compose.yml`, one `NAME=value` per line.

### HTTPS with Docker

`docker-compose.https.yml` puts [Caddy](https://caddyserver.com) in front of Hearth on ports 80 and 443. Port 8080 then
answers only on the server itself. In a file named `.env` next to it:

```bash
HEARTH_DOMAIN=hearth.example.com     # the name people type; it must point to this server
HEARTH_PASSWORD=pick-one
```

```bash
docker compose -f docker-compose.yml -f docker-compose.https.yml up -d
```

| Certificate | In `.env` |
|---|---|
| Caddy makes its own. Browsers warn until each computer trusts Caddy's root certificate. | leave `HEARTH_TLS` out |
| One from your IT department, in a `certs` folder next to the file | `HEARTH_TLS=tls /certs/hearth.crt /certs/hearth.key` |
| A free public one, for a server the internet can reach on ports 80 and 443 | `HEARTH_TLS=` (empty) |

## Native apps (MAUI)

Install the workload once:

```bash
sudo dotnet workload install maui
```

| Target | Command | Needs |
|---|---|---|
| Android | `dotnet build src/Hearth.App -t:Run -f net10.0-android` | Android SDK + JDK 17 |
| iOS simulator | `dotnet build src/Hearth.App -t:Run -f net10.0-ios` | Full Xcode |
| Mac (Catalyst) | `dotnet build src/Hearth.App -t:Run -f net10.0-maccatalyst` | Full Xcode |
| Windows | `dotnet build src/Hearth.App -t:Run -f net10.0-windows10.0.19041.0` | — |

A phone app talking straight to a model server on your PC needs that server to listen on the network, e.g.
`OLLAMA_HOST=0.0.0.0 ollama serve`, then use `http://<your-PC's-LAN-IP>:11434` (Android emulator:
`http://10.0.2.2:11434`). In LM Studio, turn on *Serve on local network*. Cleartext HTTP is allowed so LAN servers
work; use HTTPS beyond your LAN.

### Sharing the Android app

Android installs only signed apps, and updates only from the same key.

1. Make a key once, and keep the file and its password safe and out of the repository:
   ```bash
   keytool -genkeypair -v -keystore hearth-upload.jks -alias hearth -keyalg RSA -keysize 4096 -validity 10000
   ```
2. Raise `ApplicationVersion` in `src/Hearth.App/Hearth.App.csproj` for every release.
3. Put the password in the `HEARTH_KEY_PASS` environment variable for this window only, then build:
   ```bash
   dotnet publish src/Hearth.App -f net10.0-android -c Release -p:AndroidKeyStore=true \
     -p:AndroidSigningKeyStore=/full/path/hearth-upload.jks -p:AndroidSigningKeyAlias=hearth \
     -p:AndroidSigningKeyPass=env:HEARTH_KEY_PASS -p:AndroidSigningStorePass=env:HEARTH_KEY_PASS
   ```

Upload the signed `.aab` to Google Play, or share the signed `.apk` directly. Ways to distribute it:

| Way | Cost | Who gets it |
|---|---|---|
| [Private app in managed Google Play](https://support.google.com/googleplay/work/answer/9146439), from a device manager such as Intune | No registration fee | Your organization's managed devices |
| Public Google Play listing | [$25, once](https://support.google.com/googleplay/android-developer/answer/6112435) | Everyone |
| Install Hearth from the phone's browser ([Phone access](Phone-and-Notifications.md#hearth-on-your-phone-phone-access)) | Free, nothing to sign | Anyone who can reach your Hearth server |

## Configuration reference

| Setting | How to set it | Meaning |
|---|---|---|
| `Hearth:Password` | env `Hearth__Password`, or `HEARTH_PASSWORD` for the scripts / compose | Single sign-in password for the web UI |
| `Hearth:Microsoft:*` | env `Hearth__Microsoft__TenantId`, `…__ClientId`, `…__ClientSecret`, `…__AllowedUsers`, `…__PasswordSignIn` | [Sign in with Microsoft](Admin-Security-and-Permissions.md#sign-in-with-microsoft-entra-id) (Entra ID) on the web host |
| `Hearth:AllowLocalProcesses` | `--Hearth:AllowLocalProcesses=true` or env `Hearth__AllowLocalProcesses=true` | Enables local tools on the web host <a id="local-access"></a> |
| `Hearth:TrustedProxies` | env `Hearth__TrustedProxies` | Reverse proxies on other computers or in Docker to believe ([Behind a reverse proxy](Admin-Security-and-Permissions.md#behind-a-reverse-proxy)) |
| `HEARTH_CONFIG` | env | A JSON file with any of these `Hearth:` settings. Environment variables and the command line win over it. The Windows service uses one |
| `HEARTH_DATA_DIR` | env | Where data is stored (overrides the default) |
| `--data-dir <folder>` | desktop app command line | The same, for one copy of the desktop app |
| `--urls` | command line, or `ASPNETCORE_URLS` | Address and port to listen on |
| `TZ` | env | Time zone for routines (Docker) |
| `HEARTH_MARKING` | env | A [marking banner](Admin-Security-and-Permissions.md#marking-banner) (for example `CUI`) on every page and on copied chats. Can't be changed in the app while set |
| `HEARTH_MARKING_COLOR` | env | The banner's color: `green` (default), `purple`, `blue`, `red`, `orange` or `yellow` |

Older `LOCUS_*` variables and `Locus:` settings keys (from before the rename) are still read.

Everything else is set in the app and stored in `settings.json` in the data folder.

## The data folder

| Platform | Default location |
|---|---|
| macOS | `~/Library/Application Support/Hearth` |
| Linux | `~/.local/share/Hearth` |
| Windows | `%LOCALAPPDATA%\Hearth` |
| Docker | `/data` (volume `hearth-data`) |
| iOS / Android | The app's sandbox |

What's inside:

| Path | Contents |
|---|---|
| `settings.json` | All settings. API keys and MCP secrets in it are encrypted. |
| `vault.key` | The local encryption key (owner-only permissions). **Keep it with your backups.** |
| `hearth.db` | Memory, profile, people notes, chat search index (SQLite) |
| `usage.db` | Token and cost records |
| `bots.json`, `skills.json`, `channels.json`, `threads.json` | Bots, skills, chat-app links |
| `conversations/` | One JSON file per chat |
| `documents/` | Your document library and index |
| `skills/` | Approved skills as `SKILL.md` folders (readable by other agents) |
| `workspace/` | The bots' shared workspace; browser downloads in `workspace/downloads` |
| `browser-profile/`, `browser-profiles/` | The shared and per-bot browser sign-ins |
| `tasks/`, `backups/`, `models/` | Tasks, automatic backups, downloaded models (e.g. the embedding model) |
| `SOUL.md` | Hearth's personality file |
| `activity.jsonl` | The activity feed |
| `notifications.json` | The alert history the daily summary counts from (the last 300) |

## Updates

**Settings → About and updates** shows your version and looks for a new one once a day (turn that off there). When
there is one, a downloaded release shows an **Update** button in the top bar; a copy built
from source shows it only on that page.

- **Windows desktop app** (downloaded from the releases page): **Install and restart** downloads the new version,
  checks it against the release's `SHA256SUMS.txt`, closes Hearth, puts the new files in place and starts it again.
  The version you had is kept in `updates/previous` in the data folder; if copying fails, it's put back. Hearth needs
  to be able to change its own folder, so this doesn't work from a folder only administrators can write to.
- **macOS and Linux**, and copies built from source: you get the notice and a link to the release page. Update by
  downloading the new version (source: `git pull` and build again). Your data folder stays as it is.
- **What's checked.** Hearth asks GitHub's API (`api.github.com`) for the latest release; nothing from your chats or
  settings is sent. Downloads must come over HTTPS. Until releases are code-signed, the checksum shows the download
  arrived whole and matches the release, not who built it.
- **Your own source.** IT departments can point **Update source** at their own copy of the releases: an HTTPS address
  that answers like GitHub's latest-release API (`tag_name`, `name`, `body`, `html_url`, and `assets` with `name`,
  `browser_download_url` and `size`), with the same file names and a `SHA256SUMS.txt`.

Updating from 1.0.x: those versions can't update themselves, so download the new version once by hand.

## Upgrading from Locus

Hearth used to be called Locus. On first start, an old `Locus` data folder and database are moved to the new names
automatically; old environment variables still work.
