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

## How to work with it: A to Z

The whole path — from buying servers to a connected client. Points 1–4 are about the servers,
5–8 about the application, 9 is about moving to another country without touching client configs.

### 1. What servers you need

The minimum that runs everything with headroom (one or two services per node):

| Parameter | Minimum |
|---|---|
| Cores | 1+ |
| RAM | 1024+ MB |
| Disk (NVMe) | 10+ GB |
| Network | 100+ Mbit, fair-share |
| OS | Ubuntu Server 24.04+ 64-bit |

Less will boot too, but this headroom keeps docker, Caddy and Xray from running out of memory
while containers are recreated.

### 2. Two servers in different countries

You need two VPS hosts, preferably from **different** providers and in different countries:

- **VPS A — the entry.** Clients connect here. Pick something close to you: the lower the
  latency to A, the more responsive the connection feels.
- **VPS B — the exit.** Traffic leaves to the internet from here. It makes sense to place it
  outside the client's country.

> **Choose the providers yourself.** The application is tied to no hosting company; the links
> below are just examples, not ads and not referral links. Prices, locations and policies
> change — check the provider's site.

Examples for orientation:

| Role | Example | Notes |
|---|---|---|
| VPS A | https://4vps.su | has Moscow locations — low latency for clients in Russia |
| VPS B | https://justhost.ru | many European countries; IP changes are free (up to 40 times) |

**Specifically for VPS B: pick a plan where changing the IP or the country is free or cheap.**
This is not a whim: addresses get blocked, and the cheapest way out is to change the IP of B and
re-run the pipe (point 9). If IP changes are paid or absent from the panel, moving turns into
recreating the server.

What to check before paying for either server:

- **IPv4 is included** — the whole scheme is IPv4-only.
- **Traffic** without a tight cap or with plenty of headroom: all client traffic goes through B.
- **IP/country changes** are available in the panel and reasonably priced (or free).
- **SSH** is available: root or a user with `sudo`.
- The provider of B does not throttle inbound **UDP** — the tunnel runs on it.

### 3. Sign-up and first login

1. Sign up with the chosen providers and order two servers — the minimum plan from point 1 is
   enough to start.
2. When creating the server pick **Ubuntu Server 24.04 64-bit** (or newer; 22.04 works too).
3. The server appears in the panel and the details arrive by e-mail: the **IP address**, the
   **user** (usually `root`) and the **password**. If the provider lets you attach an SSH key,
   do it: key login is safer than a password.
4. Write down both IP addresses — you will need them in the application.

Nothing has to be installed on the servers by hand: the pipe installs docker and ufw if missing.

### 4. Plan the internal addresses

The two internal networks must not overlap each other, the client's home network or anyone
else's subnets. A working layout:

| What | Subnet | Who takes what |
|---|---|---|
| Tunnel A↔B | `10.10.10.0/24` | A — `10.10.10.1/24`, B — `10.10.10.2/24` |
| AmneziaWG service clients | `10.20.20.0/24` | the server — `10.20.20.1/24`, devices get addresses from it |

Rules that save you half of the trouble:

- **The tunnel gets its own network**, only between A and B: `10.10.10.x/24`.
- **Service client networks are separate**: the first service `10.20.20.x/24`, the second
  `10.30.30.x/24`, and so on. That keeps routes from overlapping.
- Client networks **must not overlap** the tunnel network or each other on the same node.
  The application checks this before touching the servers and names the conflict plainly.
- **Do not pick a subnet your own home network already uses** (a common case is
  `192.168.1.0/24` or `10.0.0.0/24`): the client cannot tell which traffic should go into the
  VPN and which should stay local.

### 5. Build the project in the application

1. Menu "Add" → "VPS" twice: nodes A and B. Put the IP and SSH access (password or private key)
   into the cards.
2. "Add" → "Tunnel": side A is node A, side B is node B, addresses from point 4.
3. "Add" → the service you need (AmneziaWG, for instance), then drag the route onto its card —
   the tunnel. For a single host drag a VPS instead of a tunnel: that is direct mode.
4. Fill in the service fields: the client subnet from point 4 and the public port on A.
   Every field has a hint underneath.
5. Save the project: "File" → "Save" (Ctrl+S).

### 6. Run the pipe

Menu "Pipe" → "Prepare nodes…" → "Start". The **configuration check** runs first, before the
first SSH connection: overlapping subnets, busy ports, missing addresses. If something is wrong
you get the list of reasons and nothing on the servers is touched.

After that the steps go along the graph: SSH → disk space → docker → tunnel → routing →
services. Each has its own status; if one fails, its card expands into a breakdown: nested
errors, command output, stack traces.

### 7. Take the client connections

The share button on a service card opens a window with the configuration file, the link and a
QR code — copy them, save them to a file or open the link in a client. The content holds private
keys: hand it over in person.

### 8. Verify that it works

- Every step in the run window is green.
- The link in the share window points at the address of **node A**, not B.
- The client is connected and its external IP equals the address of **B**, not A. That is the
  double hop working.

### 9. Another country in a couple of minutes, without touching client configs

The client connects **to node A** and never learns the address of B: B is visible only from
inside the tunnel. So changing the country means changing **B**, not A.

The procedure:

1. In the provider's panel change the **IP or the country of VPS B** (justhost allows up to
   40 free changes).
2. In the application open the card of node B and enter the new IP.
3. "Pipe" → "Prepare nodes…" → "Start".

Client configs, links and QR codes **stay the same**: they carry the address of A and the port
on A, and neither changed. Keys and secrets live in the project model, so the same ones come up
on the new B; Caddy re-issues the certificate if the service has a domain.

What not to do, and what to keep in mind:

- **Changing the IP of A breaks clients**: their configs contain the address of A, so the configs
  must be reissued and redistributed.
- **A custom domain** (Telegram WebProxy) is bound to A: changing B does not affect it.
- Before changing an IP, make sure the provider does not treat the old address as part of the plan.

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

## Install without building

Nothing has to be compiled: ready-to-run builds are on the **Releases** page.

1. Open the releases page: **https://github.com/interbee80/DoubleHop/releases**
2. In the latest release download **one** of the four archives (which one — see the table below):
   `DoubleHop-<version>-win-x64-self-contained.zip`.
3. Unzip it into any folder — there is no installer and no administrator rights are needed.
4. Run `DoubleHop2.exe` from the unpacked folder.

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
does not start on an x64 runtime. Get the runtime here:
https://dotnet.microsoft.com/download/dotnet/10.0 → **Desktop Runtime**.

### If Windows refuses to start it

**"Windows protected your PC"** (SmartScreen) is the usual warning for new software without a paid
developer signature. Click "More info" → "Run anyway".

**Integrity check.** Each release lists SHA256 checksums for all four archives. Verify like this:

```powershell
Get-FileHash .\DoubleHop-<version>-win-x64-self-contained.zip -Algorithm SHA256
```

The value must match the one in the release; if it does not, the download is corrupt — download
again.

**Where settings live.** The application installs nothing system-wide: the language choice and
the project history are kept in `%APPDATA%\TunnelConstructor\settings.json`.

If the application reports that the settings could not be saved, the project file itself is fine:
what needs fixing is `settings.json`. Check whether it (or its folder) has the read-only attribute
(`attrib "%APPDATA%\TunnelConstructor\settings.json"`), the permissions on the file, and whether
Windows Defender Controlled folder access blocks the write. After that the app will record the
project history again.

Prefer to build it yourself — see "Build, run, tests" in part 2.

## Support the project

The project is free and ad-free. If it turned out useful, you can support development:

- **Donatty** — https://donatty.com/theinterv
- **Lava** — https://app.lava.top/2956021710

The same links are inside the application: the animated button next to the language flag in the
top right corner of the main window.

## Requirements

- **Application:** Windows, .NET 10 SDK (WPF) — for building from source only; ready-made builds
  need just the .NET Desktop Runtime from the table above.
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
| `DoubleHop.Mobile` | Android app (MAUI, `net10.0-android`): a monitoring remote for nodes |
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

### Android app

`DoubleHop.Mobile` is a separate project and is deliberately **not** part of `DoubleHop.slnx`:
the solution build and the release workflow do not install the `android` workload, and adding
the project there would break the desktop release. Build it on its own:

```sh
dotnet build DoubleHop.Mobile/DoubleHop.Mobile.csproj -c Debug
```

It needs the `android` workload (`dotnet workload install android`), an Android SDK with the
`android-36` platform and JDK 17. The package lands in
`DoubleHop.Mobile/bin/Debug/net10.0-android/android-arm64/`.

The debug APK is signed with the key from `%LOCALAPPDATA%\Xamarin\Mono for Android`. If that
directory is unavailable (sandbox, another account), put the key inside the project and point
at it explicitly:

```sh
keytool -genkeypair -keystore DoubleHop.Mobile/obj/debug.keystore -storepass android \
  -keypass android -alias androiddebugkey -keyalg RSA -keysize 2048 -validity 10000 \
  -dname "CN=Android Debug,O=Android,C=US"

dotnet build DoubleHop.Mobile/DoubleHop.Mobile.csproj -c Debug \
  -p:AndroidKeyStore=true -p:AndroidSigningKeyStore=obj/debug.keystore \
  -p:AndroidSigningKeyAlias=androiddebugkey \
  -p:AndroidSigningStorePass=android -p:AndroidSigningKeyPass=android
```

Install onto a connected device or emulator:

```sh
adb install -r DoubleHop.Mobile/bin/Debug/net10.0-android/android-arm64/com.interbee80.doublehop-Signed.apk
```

A ready APK is also built in CI by the separate `android` job (`.github/workflows/release.yml`)
and lands in the run artifacts as `android-apk` — no local SDK needed. The job does not block the
desktop release: an Android build failure does not hold back the WPF archives.

**About trimming in Release.** MAUI enables trimming in the Release configuration, while the
project file is read through `System.Text.Json` entirely via reflection. The trimmer cannot see
that the model types are needed by the serializer and would cut them without an explicit hint —
project loading would fail on the phone while all tests stay green. That is why `DoubleHop.Core`
is excluded from trimming (`TrimmerRootAssembly` in `csproj`). Once the core gains a
`JsonSerializerContext`, this can go away.

The mobile app is a **monitoring remote**, not an editor: the project arrives as a file
(“Open project” → system picker) and is read-only from then on. The graph canvas is not drawn
on a phone.

There are three screens:

- **Nodes** — the list with load (CPU, RAM, HDD) refreshed on a timer.
- **Node** — opened by tapping a row: what is deployed there and in what state. The list of
  services and tunnels is built by the core (`Core/Monitoring/NodeDeployment.cs`) using the same
  placement rule as the pipe: tunnel services keep their container on the side named by the
  protocol registry, direct ones on their route node. The state (“running”, “stopped”, “not
  deployed”) comes from `NodeProbe` in **one** SSH command together with the load: a separate
  status poll would double the number of connections. Polling is button-driven rather than
  timed — a node is opened for a few seconds.
- **Service** — opened by tapping a service on the node screen: route, address with port,
  protocol settings and ready-to-use connections. All content is assembled by the core
  (`Core/Models/ServiceCard.cs`): links come from the same `ShareFactory` as in the desktop app,
  warnings from the protocol validator, and fields such as the interface or domain are described
  by the protocol itself through the registry. A link or config is copied with one button.

Passwords in a project file are protected by the provider of the platform that saved them:
DPAPI on Windows, Keystore on Android. A project that came from a computer opens on a phone,
but its secret does not decrypt there — the app lists such nodes and asks for the password
again. The entered password stays in the device Keystore and the project file is not modified,
so it still opens on the computer.

## What the tests check

257 tests: config and shell-command generation, the pipe graph and step
dependencies, the configuration validator, project serialization, permissions and ports, the
Telegram key source race, project import on a phone, the “who needs a password” rule, service
placement per node and container-state parsing, plus guard scanners:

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
