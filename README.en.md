<div align="center">

[Русский](README.md) | **English**

</div>

# DoubleHop

**Design and deploy VPN and proxy stacks on VPS hosts from a single window.** You draw the
project as a diagram, and a verified configuration goes to the servers over SSH: the tunnel,
the services, the firewall, routing, plus links and QR codes for clients.

---

# Part 1. For users

## What the application does

You draw your network as a diagram — hosts, the tunnel between them, services — and press
"Start". The application connects to the servers over SSH and deploys exactly what is drawn:
containers, configuration files, firewall rules and routes. At the end you take ready-to-use
client connections: a configuration file, a link or a QR code.

The servers do not need any manual preparation: docker and ufw are installed by the app
if they are missing.

## The idea: two hops

A client connects to **node A**, and its traffic leaves to the internet from **node B**.
To an outside observer the entry and the exit are different addresses at different providers;
the two nodes are linked only by an encrypted AmneziaWG tunnel.

```
client ──AmneziaWG──▶ A (entry)         ┌─ awg1: clients ─┐
                      │                 │ ip rule/table   │
                      └──tunnel awg0───▶ B (exit) ──NAT──▶ internet
```

The same service can also be deployed **directly** — on a single VPS, without a second node.

## What it can deploy

| Service | What gets deployed |
|---|---|
| **AmneziaWG** | an obfuscated interface (`Jc/Jmin/Jmax`, `S1–S4`, `H1–H4`), device peers, configs and QR codes for clients |
| **Tunnel A↔B** | AmneziaWG between two VPS hosts: server on B, client on A, handshake wait, client subnet routing, NAT on exit |
| **Telegram MTProxy** | `mtproto-proxy` in a container: padded mode or FakeTLS with a domain, several secrets, channel tag, `tg://` link |
| **Telegram WebProxy** | `tproxy` + Caddy: domain, Let's Encrypt certificate, cover site, `tg://webproxy` link |
| **SOCKS5** | `3proxy` with login and password, connection limit, `socks5://` link |
| **VLESS + Reality** | Xray-core: disguised as someone else's website, no domain or certificate needed, `vless://` link |

Also: port forwarding from A into a container on B, Telegram external keys
(`proxy-secret`, `proxy-multi.conf`), ufw rules, NAT and forwarding, connection sharing.

## How to work with it

1. **Add nodes.** Menu "Add" → "VPS". Each node needs an address and SSH access
   (a password or a private key).
2. **Add a tunnel** (if you need a double hop) and set its sides: A is the entry, B is the exit.
3. **Add services** from the same menu and drag a route onto the service card —
   a tunnel or a direct VPS.
4. **Fill in the cards.** Every field has a hint underneath; contradictions are reported
   immediately, before any server is touched.
5. **Menu "Pipe" → "Prepare nodes…"** opens the run window. Press "Start" and the steps go
   along the graph, each with its own status. If something fails, the step card expands into
   a breakdown: nested errors, command output and stack traces.
6. **Take the connections.** The share button on a service card opens a window with the
   configuration file, the link and a QR code — copy them, save them to a file or open the
   link in a client.

The project is saved into a JSON file: "File" → "Save" (Ctrl+S), "Save as…" (Ctrl+Shift+S),
"Open…" (Ctrl+O). Recent projects are available under "File" history.

## Interface language

The whole interface is translated and switches **without a restart**.

- The **language flag** sits in the top right corner of the main window. A click opens a list
  of every available language under its own name; the current one is checked.
- The choice applies immediately to all open windows: menus, field labels, hints, pipe step
  titles, validation texts.
- The selected language is remembered and applied on the next start.
- On the very first run the system language is used if it exists among the language files,
  otherwise English.
- Results that are already on screen are not rewritten: an error text or a step result formed
  before the switch stays in the language it was produced in.

Adding a new language needs no programming — see "Localization files" in part 2.

## Settings window

"File" → "Settings…": node polling interval, answer timeout and the "degraded" response
threshold. Values are range-checked as you type; changes apply right after saving.

## Install

Ready-to-run builds are on the **Releases** page. Every release ships four archives:
two architectures × two build kinds.

| Archive | Size | Requires on the PC |
|---|---|---|
| `DoubleHop-<version>-win-x64-self-contained.zip` | ~150 MB | **nothing** — the .NET runtime is bundled |
| `DoubleHop-<version>-win-x64-framework-dependent.zip` | ~10 MB | .NET Desktop Runtime 10.0 **x64** |
| `DoubleHop-<version>-win-x86-self-contained.zip` | ~140 MB | **nothing** — the .NET runtime is bundled |
| `DoubleHop-<version>-win-x86-framework-dependent.zip` | ~10 MB | .NET Desktop Runtime 10.0 **x86** |

Most users want **x64** — a regular 64-bit Windows. Take **x86** for 32-bit Windows or when a
32-bit process is required for other reasons.

Take **self-contained** if you do not want to install anything. If .NET Desktop Runtime 10.0 is
already installed, take **framework-dependent**: it is more than ten times smaller, and runtime
updates arrive system-wide. The runtime bitness must match the archive bitness: a 32-bit build
does not start on an x64 runtime.

Unzip into any folder and run `DoubleHop2.exe`; no installation step is needed.

## Requirements

- **Application:** Windows, .NET 10 SDK (WPF).
- **Nodes:** Linux (Ubuntu/Debian, RHEL/Fedora, Arch) reachable over SSH as root or as a user
  with `sudo`. Docker and ufw are installed by a step if they are missing.
- **Network:** IPv4. Both nodes must reach each other over UDP on the tunnel port.

---

# Part 2. Technical description

## Solution layout

| Project | Purpose |
|---|---|
| `DoubleHop.App` | WPF application (`net10.0-windows`, `WinExe`). The assembly is named `DoubleHop2`, the executable is `DoubleHop2.exe` |
| `DoubleHop.Core` | models, deployment, localization. References `PresentationFramework` but contains no WPF markup: the UI-independent layer |
| `tests/DoubleHop.Tests` | xUnit: configs, pipe graph, validator, serialization, XAML and localization scanners |

`Core` never references `App` — the dependency goes one way only. The reverse is forbidden
and is checked during review.

## The model is the source of truth

The project (nodes, tunnels, services and their parameters) is data stored as JSON.
Configs, compose files, start scripts and links are **generated from the model**: the file on
the server is rewritten by a run, so "I edited it by hand on the node" does not exist as a
state — the divergence is visible and is fixed by running again.

## The pipe is a graph of steps

Deployment is assembled into a graph with dependencies:

```
Config check → SSH → disk space → docker ─┬─ firewall → service ports
                                           └─ container reset → image
                              tunnel → routing → services → image cleanup
```

Steps of different nodes run in parallel. Every step is idempotent: files are compared by
SHA-256, a container is recreated only when its description changed, firewall and NAT rules
are replaced rather than duplicated.

**Errors explain the cause.** The configuration check runs before the first SSH connection and
lists every contradiction in the model at once; the tunnel step waits for a handshake rather
than for "container started", and on failure shows the logs of both sides.

## Protocol registry

Adding a service is a single entry in `Core/Services/ServiceKinds.cs`: menus, serialization,
the validator, the pipe builder, sharing and container names all pick it up automatically.

## Localization

- **Strings live in files, not in code.** The reference is
  `DoubleHop.App/Languages/en.json`, with `ru.json` next to it. The files are copied to the
  output and publish directories as ordinary files.
- **Any language without a rebuild.** Drop `de.json` into `Languages` next to
  `DoubleHop2.exe` and the language appears in the menu after a restart. Missing keys fall
  back to English; a missing key is shown as its own name.
- **Format.** `schema`, `code`, `name` (the language's own name), `flag` (base64 PNG, 32×32),
  `pluralRule`, and a flat `strings` dictionary with named `{name}` placeholders.
- **Core.** `DoubleHop.Core/Localization`: `Localizer` (`T`, `F`, `Plural`), `LanguageInfo`,
  `PluralRules` (`one-other`, `ru`, `uk` rules), `LanguageFileParser`. The language snapshot is
  immutable and swapped atomically, so the background pipe never sees a half-updated state.
- **Presentation.** The `{loc:Tr Key}` markup extension returns a binding to the `Loc`
  singleton; on a language change it raises `PropertyChanged` and every label is redrawn.
  Field labels and hints come from model attributes (`[DisplayName]`, `[Description]`) through
  converters that also observe the language.
- **The selected language** is stored in `%APPDATA%\TunnelConstructor\settings.json` (the
  `Language` field, next to the project history). The `DOUBLEHOP_WORKSPACE` environment
  variable relocates that directory.
- **Culture.** Only `CurrentUICulture` is changed; `CurrentCulture` is left alone, so numeric
  input such as "12.5" or "12,5" keeps working exactly as before.

### What is localized and what is not

Everything the user sees is localized: windows, menus, labels, hints, enum values, step titles
and results, validation and error texts, dialogs.

**Not localized** is anything that travels to the node: `compose.yaml`, `start.sh`, `awg0.conf`,
`3proxy.cfg`, `server.json`, `Caddyfile`, `ufw`/`iptables` commands. That content is a
deployment artifact, not an interface. Protocol names (`AmneziaWG`, `MTProto`, `VLESS`,
`SOCKS5`, `VPS`) stay as they are — they are brands.

## Build, run, tests

```sh
dotnet build DoubleHop.slnx          # whole solution
dotnet run --project DoubleHop.App   # the application
dotnet test tests/DoubleHop.Tests    # tests
```

Building the test project alone does **not** compile `DoubleHop.App`, so markup errors stay
invisible; build the solution when you touch the interface.

The tests read application files straight from disk (the markup and localization scanners),
so they must be run from inside the repository.

## What the tests check

177 tests in 22 files: config and shell-command generation, the pipe graph and step
dependencies, the configuration validator, project serialization, permissions and ports, the
Telegram key source race, plus guard scanners:

- no Russian UI literals are left in the application markup and code;
- `Core` contains no user-visible Russian strings (generated content and the transliteration
  table are excluded on purpose);
- every key referenced by markup and code exists in `en.json`;
- `ru.json` covers every English key and placeholder sets match across translations;
- the language flag is a real 32×32 PNG in base64;
- bindings in property forms resolve against the `DataContext` type.

## Repository structure

| Path | Contents |
|---|---|
| `DoubleHop.Core/Models` | project model: nodes, tunnels, services, peers, sharing, hint keys |
| `DoubleHop.Core/Deployment` | config and compose builders, pipe steps, SSH, firewall, routing, validation |
| `DoubleHop.Core/Localization` | localizer, plural rules, language file parser |
| `DoubleHop.Core/Services` | protocol registry and each protocol's contribution to the pipe |
| `DoubleHop.Core/Storage` | settings and project history (`settings.json`) |
| `DoubleHop.App` | WPF interface: scheme canvas, cards, run window, sharing, themes |
| `DoubleHop.App/Languages` | `en.json`, `ru.json` — the localization files |
| `tests/DoubleHop.Tests` | xUnit tests and scanners |
| `docs` | task specifications and reviews (in Russian) |
| `artifact` | reference material: original Amnezia scripts, source of the dark window title |

## Security

- Secrets and keys are generated by the application and are sent nowhere except your own nodes.
- Files holding secrets (`secret`, `profiles.json`) are given `600` permissions.
- Private keys from configs, links and QR codes are never written to the pipe log.
- ufw is enabled only after the SSH port has been allowed — otherwise the node would become
  unreachable.

## Limitations

- IPv4 only: routing, NAT and rules are built for `ipv4`/`iptables`; IPv6 is not supported in
  the tunnel (client configs deliberately do not ask for `::/0`).
- Firewall management covers ufw only; firewalld and provider panels are never touched.
- The application runs on Windows; the servers themselves are Linux with docker.
- The dark window title works on Windows 10 (17763+) and Windows 11; on older systems the
  window keeps the light system title bar.

## License

Dual, pick either: **MIT** or **Apache-2.0**.

- [`LICENSE-MIT`](LICENSE-MIT) — the short permissive license.
- [`LICENSE-APACHE`](LICENSE-APACHE) — the same plus an explicit patent grant.

You may use this project under the terms of either of them. Choosing just one requires no
change to the code — simply reference the file you picked.

Third-party libraries (QRCoder, SSH.NET, ZXing.Net, xUnit) are distributed under their own
licenses — see their NuGet packages.

