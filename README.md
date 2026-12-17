<p align="center">
  <img src="assets/logo.svg" width="128" height="128" alt="Pubwiz logo: a wizard's hat with an arrow launching from its tip">
</p>

<h1 align="center">Pubwiz</h1>

<p align="center">
  <b>The publish wizard for .NET.</b><br>
  Pick your projects and where they go. Pubwiz does the rest.
</p>

<p align="center">
  <a href="https://www.nuget.org/packages/Pubwiz"><img src="https://img.shields.io/nuget/v/Pubwiz?style=flat-square&logo=nuget&label=nuget&color=8a6cff" alt="NuGet version"></a>
  <a href="https://www.nuget.org/packages/Pubwiz"><img src="https://img.shields.io/nuget/dt/Pubwiz?style=flat-square&color=8a6cff" alt="NuGet downloads"></a>
  <a href="https://github.com/SaifAqqad/Pubwiz/actions/workflows/build.yml"><img src="https://img.shields.io/github/actions/workflow/status/SaifAqqad/Pubwiz/build.yml?branch=main&style=flat-square&label=build" alt="Build status"></a>
  <img src="https://img.shields.io/badge/.NET-10-512bd4?style=flat-square&logo=dotnet" alt=".NET 10">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-Unlicense-blue?style=flat-square" alt="License: Unlicense"></a>
</p>

<p align="center">
  <img src="assets/screenshots/publishing.png" alt="Pubwiz publishing four projects in parallel, with live steps and build output">
</p>

## What it does

Pubwiz is the publish step of Visual Studio, in your terminal. It uses the publish profiles (`.pubxml`) already in
your repository, so it works next to Rider, VS Code or Visual Studio, on any OS. Pick the projects you want, choose a
profile for each one (or make a new one), and watch them build and deploy side by side.

What sets it apart:

- **Web Deploy to IIS from macOS and Linux.** Pubwiz has its own Web Deploy client, so you don't need Windows or
  `msdeploy.exe` to publish to an IIS server.
- **Several projects in one go,** in the order you choose (e.g. the API and the worker together, then the web app),
  with each one's build output on screen as it runs.
- **Azure from the same wizard:** App Service, Function Apps, WebJobs and Container Apps, signed in with the Azure CLI,
  and Static Web Apps (Blazor WebAssembly) without Node or the SWA CLI.

It also:

- saves a batch of projects as a preset in `pubwiz.json`, so a release is one command, on your machine or in CI
- imports `.publishsettings` files from Azure and IIS
- switches an Azure app to the .NET version your project is built for before deploying (e.g. .NET 10 to .NET 11), as Visual Studio does
- runs commands over SSH before and after an SFTP upload, e.g. to restart a service
- shows the git branch, the last commit and any commits you haven't pulled before you publish

## Install

Pubwiz is a [.NET tool](https://learn.microsoft.com/dotnet/core/tools/global-tools). It needs the [.NET 10 SDK](https://dotnet.microsoft.com/download) or later.

```bash
dotnet tool install -g Pubwiz
```

Update it later with `dotnet tool update -g Pubwiz`.

To try it without installing anything, run it once with `dnx` (part of the .NET 10 SDK):

```bash
dnx Pubwiz
```

## Quick start

Run it in a folder with a solution or project:

```bash
dotnet pubwiz
```

**1. Pick the projects.** Type to search, press <kbd>Space</kbd> to select several for a batch (<kbd>Ctrl</kbd>+<kbd>A</kbd> selects all; selected projects move to a section at the top, and <kbd>Tab</kbd> jumps between it and the list), or <kbd>Enter</kbd> to publish just the highlighted one.

<p align="center"><img src="assets/screenshots/select-projects.png" alt="Three projects selected and moved to the Selected section above the rest of the list"></p>

**2. Pick a profile for each one**, or create one. Press <kbd>→</kbd> on a profile for its options: **Edit name** or **Delete**. New profiles start from a target, grouped by where the app is going:

<p align="center"><img src="assets/screenshots/choose-target.png" alt="Choosing a publish target, grouped into Local, Servers, Azure and Containers" width="820"></p>

**With several projects, choose the order.** Each project gets a number: lower numbers are published first, and projects with the same number are published at the same time. Type a number (or use <kbd>←</kbd>/<kbd>→</kbd>) to move the highlighted project to that step, <kbd>A</kbd> puts everything at the same time, <kbd>O</kbd> one after another. The list stays sorted into steps, and the line below it says what will happen, e.g. *Api and Worker at the same time, then Web*. Each project is a full build, so publishing more than 4 at the same time tends to slow them all down: the confirm step then offers to publish 4 at a time. The confirm page shows the steps again and can **Change the order** before publishing.

<p align="center"><img src="assets/screenshots/choose-order.png" alt="Choosing the order: Shop.Api and Shop.Worker at the same time, then Shop.Web, then Shop.Cli" width="820"></p>

Every list can be searched by typing. <kbd>Esc</kbd> or <kbd>Ctrl</kbd>+<kbd>C</kbd> in the later steps goes back to the project list, with your projects still selected and the profiles you picked as the defaults, e.g. to add another project.

**3. Watch it publish**, then export the logs or a report if you need them:

<p align="center"><img src="assets/screenshots/results.png" alt="The results table after publishing, with export options" width="750"></p>

## Targets

- **Local:** folder, zip file
- **Servers:** IIS (Web Deploy, from Windows, Linux and macOS), FTP/FTPS, SFTP (optionally running commands over SSH before and after the upload)
- **Azure:** App Service, Function Apps, WebJobs, Container Apps, Static Web Apps (Blazor WebAssembly)
- **Containers:** Docker/Podman (or Apple container and WSL container, with the .NET 11 SDK), tarball, any registry
- **Mobile:** Android (`.aab`, `.apk`), iOS (`.ipa`, macOS only)

Azure targets sign in with the [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli) or use a `.publishsettings` file. Dockerfile builds need Docker or Podman.

## Commands

| Command | Description |
|---|---|
| `dotnet pubwiz [path]` | Pick projects and profiles, then publish. `path` can be a folder, solution or project. |
| `dotnet pubwiz --preset <name>` | Publish a saved preset without the wizard. |
| `dotnet pubwiz --project <name> --profile <name>` | Publish specific projects without the wizard (`--project` is repeatable). |
| `dotnet pubwiz transform [path]` | Write the transformed `web.config` a publish would produce, without publishing. |
| `dotnet pubwiz presets list` | Show the presets in `pubwiz.json`. |
| `dotnet pubwiz presets export <name>` | Write one preset to its own file, to run with `--preset-file`. |
| `dotnet pubwiz servers set <server>` | Save a user name and password for a server; Web Deploy, FTP and SFTP profiles for it use them instead of their own. |
| `dotnet pubwiz servers list` / `remove <server>` | Show or forget the saved server logins. |

<details>
<summary><b>All publish options</b></summary>

| Option | Description |
|---|---|
| `-c`, `--configuration` | Build configuration, overriding the profiles' (e.g. `Release` or `Debug`). |
| `--os <OS>` | The OS to build for (`win`, `linux` or `osx`) when the target doesn't decide it: folders, zips, FTP and SFTP. Add the architecture to set both, e.g. `--os linux-arm64`. See [Platform](#platform). |
| `-a`, `--arch <ARCH>` | The architecture to build for: `x64`, `arm64`, `x86` or `arm`. See [Platform](#platform). |
| `--tag <TAG>` | The image tag for container profiles, instead of each profile's tags: local images, tarballs, any registry (ACR included) and Azure apps, which run the first tag. Repeatable or comma separated, e.g. `--tag 1.4.0 --tag latest`. The confirm page can change it too. |
| `--preset <NAME>` | Run a saved preset from `pubwiz.json`. |
| `--preset-file <FILE>` | The preset file to use (default: `pubwiz.json` in the folder or its parents). |
| `--project <NAME>` | Publish this project (name or `.csproj` path) without the wizard; repeatable. Add `:N` to set its order, e.g. `--project Shop.Api:1 --project Shop.Worker:1 --project Shop.Web:2` (the same number publishes at the same time). Needs `--profile`. |
| `--profile <NAME>` | The publish profile used with `--project`. |
| `-y`, `--yes` | Don't ask for confirmation, and skip the menu after publishing. |
| `--all` | Also list projects that normally aren't published (libraries, tests, Aspire AppHosts). |
| `--parallel <N>` | The most projects to publish at the same time within a step (default: no limit, or the preset's). Each one is a full build, so 4 is recommended; the confirm step offers it when more would run at once. When no project has an order, how many of them to publish at once (default 1). Parallel jobs build in their own folder (`obj/pubwiz-build/<profile>`), so projects that share a library don't lock each other's files. |
| `--no-sync-deploy` | Deploy each project as soon as it's built. By default, projects published at the same time wait for each other and deploy together. See [Deploying together](#deploying-together). |
| `--no-app-offline` | Keep IIS apps running while publishing. By default Web Deploy takes the app offline with `app_offline.htm` so locked files can be replaced (FTP/SFTP follow their profile). |
| `--what-if` | Build, then only show what Web Deploy would change on the server (adds, updates, deletes), without deploying. Other targets fail with a message. |
| `--show-log` | Show live build output while publishing (toggle with <kbd>L</kbd>; <kbd>←</kbd>/<kbd>→</kbd> switch between projects). |
| `--log-lines <N>` | How many lines of live output to show (default 10). |
| `--report <FILE>` | Write a report after publishing (`.json` or `.csv`). |
| `--log-dir <FOLDER>` | Write each project's full log to this folder. |
| `--verbose` | Use detailed build output. |

</details>

## Presets

Presets save a batch of projects and profiles, so the next publish is one command. Save one from the wizard: choose **Save a profile as a preset** in a project's profile list, **Save this selection as a preset** before publishing several projects, or **Save as a preset** once publishing is done. They're stored in `pubwiz.json` next to your solution:

```json
{
  "presets": {
    "release": {
      "configuration": "Release",
      "projects": [
        { "path": "src/Shop.Api/Shop.Api.csproj", "profile": "Production", "order": 1 },
        { "path": "src/Shop.Worker/Shop.Worker.csproj", "profile": "Production-WebJob", "order": 1 },
        { "path": "src/Shop.Web/Shop.Web.csproj", "profile": "Production", "order": 2 }
      ]
    }
  }
}
```

```bash
dotnet pubwiz --preset release
```

`order` works like in the wizard: Shop.Api and Shop.Worker are published at the same time, then Shop.Web once they're both done (even if one failed). Add `"parallel": 2` to publish at most 2 at a time within a step. Presets without `order` publish their projects one after another, or `parallel` at a time. Before publishing a preset, **Change the order** on the confirm page can save the new order back to it.
Add `"os": "linux"` and `"arch": "arm64"` to choose the platform, like `--os` and `--arch` (see [Platform](#platform)).

When a `pubwiz.json` exists, the wizard also offers its presets before asking for projects.

## Deploying together

Projects with the same order number go live at the same time: each one is built and packaged, then waits until the others are ready too, and they all deploy (upload, sync, update the app) at once. A waiting project is marked with `…` and says which projects it's waiting for. If one of them fails to build, the others are deployed without it.

`--parallel` limits how many are built at the same time; a waiting project makes room for the next build, and the deploys themselves aren't limited. With `--parallel 1` the projects are published one after another, without waiting. Pass `--no-sync-deploy` to deploy each project as soon as it's built.

Folders, zips, local images and app packages don't wait. Neither do images the .NET SDK pushes to a registry, since it builds and pushes in one go; for Azure container apps it's the app update that's done together.

## Platform

Each project is built for the OS and architecture it will run on, so an app published from a Mac to IIS gets a Windows `.exe`, not a macOS one. The confirm page shows what each project is built for, and **Change the platform** picks another (e.g. `Linux arm64`).

The **OS** is the first of these that applies:

1. The profile's own `RuntimeIdentifier`.
2. The target: IIS (Web Deploy) is Windows, an Azure app is Linux or Windows (from the app's `IsLinux`), and SDK container images are Linux.
3. The OS you choose: `--os`, a preset's `"os"`, or the confirm page. Used for folders, zips, FTP and SFTP, and Azure profiles that don't say which OS the app runs on.
4. This machine's.

The **architecture** is the profile's, then the one you choose (`--arch`, a preset's `"arch"`, or the confirm page; it applies even when the target decides the OS, e.g. `--arch arm64` for images on Arm servers), then x64 for servers, Azure Linux apps, registries and other OSes, or this machine's for its own OS and for local container images. Azure Windows apps and their WebJobs are built for any CPU (no `-r`), since they run 32-bit unless the app's "64 Bit" platform setting is on; self-contained ones get x64.

```bash
dotnet pubwiz --os linux-arm64     # a Raspberry Pi over SFTP
dotnet pubwiz --arch arm64         # Arm container images, or this machine's OS on arm64
```

When nothing is chosen and the target can't tell, `dotnet publish` runs without `-r`, as before. Blazor WebAssembly apps, Static Web Apps, MAUI apps and Dockerfile builds keep their own platform.

## CI and automation

Without a terminal (or with `CI=true`), Pubwiz never prompts. Tell it what to publish with a preset or with `--project` and `--profile`:

```bash
dotnet pubwiz --preset release --yes --report artifacts/publish.json --log-dir artifacts/logs
dotnet pubwiz --project Shop.Api --project Shop.Worker --profile Staging --yes
dotnet pubwiz --preset images --tag "$GITHUB_SHA" --tag latest --yes   # container images tagged per build
```

- **Passwords** are read from `PUBWIZ_PASSWORD_<PROFILE>` (the profile name in upper case, other characters as `_`), then `PUBWIZ_PASSWORD`, then Azure (for App Service profiles, with `az`), then the OS keychain.
- **Azure** profiles sign in with `az`; in CI, use `az login --service-principal` or a workload identity.
- **Exit codes:** `0` success, `1` a publish failed, `2` a required tool is missing, `3` invalid input, `130` cancelled.

## Passwords and secrets

Pubwiz never writes passwords into profiles. When a target needs one, it asks once and can save it in your OS keychain: `libsecret` on Linux, the Keychain on macOS, and Credential Manager on Windows. When a password is saved, publishing asks whether to use it; choose **No** to remove it from the keychain and enter another (e.g. after it changed on the server). With `--yes`, the saved password is used without asking.

For Azure App Service profiles that use publishing credentials (Zip Deploy, or Web Deploy to an App Service, e.g. from Visual Studio or a `.publishsettings` file), Pubwiz gets the password from Azure with the signed-in `az` instead of asking.

### Logins per server

To sign in to a server with your own login, whatever the profiles in the repository say, save it once for the server:

```bash
dotnet pubwiz servers set 10.0.0.5 --user deploy
```

Every Web Deploy, FTP and SFTP profile for that server (its `MSDeployServiceURL` or `PublishUrl`, matched by IP address or name as written in the profile; any port) then signs in with that user and password instead of the profile's. For SFTP it replaces the profile's SSH key too. Web Deploy profiles that sign in as the current Windows user can then publish from Linux and macOS. The user name is kept in `servers.json` in your config folder (`~/.config/pubwiz` on Linux, `~/Library/Application Support/pubwiz` on macOS, `%APPDATA%\pubwiz` on Windows) and the password in the OS keychain. For setup scripts, pass `--password-stdin`.

## IIS (Web Deploy)

Pubwiz uses `msdeploy.exe` where it's installed (Windows with Web Deploy) and its own client everywhere else, so IIS
profiles publish from macOS and Linux too. Both read the same settings from the profile:

| Profile setting | Effect |
|---|---|
| `SkipExtraFilesOnServer` | `true` keeps files on the server that aren't part of the app; `false` deletes them. |
| `MSDeployUseChecksum` | `true` compares files by checksum instead of size and date, so unchanged files aren't copied again. The built-in client does this for files up to 64 KB and always copies larger ones. |
| `MsDeploySkipRules` items | Files or folders to leave alone, as Visual Studio writes them (example below: keep uploads while deleting other extra files). |
| `AllowUntrustedCertificate` | Accepts the server's self-signed certificate (Pubwiz also asks when it isn't trusted). |

```xml
<ItemGroup>
  <MsDeploySkipRules Include="KeepUploads">
    <ObjectName>dirPath</ObjectName>
    <AbsolutePath>wwwroot\\uploads$</AbsolutePath>  <!-- a regular expression: \\ is one backslash -->
    <SkipAction>Delete</SkipAction>                 <!-- optional: only never delete -->
  </MsDeploySkipRules>
</ItemGroup>
```

The app is taken offline (`app_offline.htm`) while copying unless you pass `--no-app-offline`, and `--what-if` shows
the changes without making them.

## Linux and Windows servers over SSH

SFTP profiles can run a command on the server before uploading and another one after, e.g. to stop and restart the
app's service. The wizard asks for them; in a profile they're `PubwizSshPreDeployCommand` and `PubwizSshPostDeployCommand`:

```xml
<PubwizSshPreDeployCommand>sudo systemctl stop shop</PubwizSshPreDeployCommand>
<PubwizSshPostDeployCommand>sudo systemctl restart shop</PubwizSshPostDeployCommand>
```

They use the same login as the upload and run in the server's own shell: bash or sh on Linux, cmd or PowerShell on
Windows (whichever OpenSSH is set up with). `$(ProjectName)`, `$(Configuration)` and the other MSBuild variables are
filled in first; anything else, like `$(whoami)`, is left for the shell. Their output goes to the log, and a non-zero
exit code fails the publish. `sudo` can't ask for a password, so allow the command without one (`NOPASSWD` in sudoers).

## Azure App Service .NET version

Before deploying to an App Service app or Function App (or a deployment slot), Pubwiz makes sure it runs the .NET
version the app is built for, as Visual Studio does. When a project moves to .NET 11 and the app still runs .NET 10,
Pubwiz checks that Azure offers .NET 11 for that kind of app on its OS (the versions `az webapp list-runtimes` lists),
switches the app to it, and then deploys. An app built for an older version than the Azure app runs is switched back the
same way, since on Linux it wouldn't start otherwise. Only that one setting changes:

| App | Setting | Example |
|---|---|---|
| Linux App Service app | `linuxFxVersion` | `DOTNETCORE\|10.0` → `dotnet\|11` (Azure's name for .NET 11 and later) |
| Linux Function App | `linuxFxVersion` | `DOTNET-ISOLATED\|10.0` → `DOTNET-ISOLATED\|11.0` |
| Windows app | `netFrameworkVersion` | `v10.0` → `v11.0` |

The version is read from the published app's `.runtimeconfig.json`, and the switch is the "Check .NET version" step,
right before "Deploy to App Service" (in a batch, it waits for the other projects like a deploy, since it restarts the
app). It needs `az` signed in with permission to change the app's settings (e.g. Website Contributor). If Azure doesn't
offer the version yet (the error lists the versions it offers), or the switch fails, the publish stops before deploying,
because the app wouldn't start: build for a version Azure offers, or publish self-contained.

Self-contained apps (they bring their own runtime), apps that run a container or another language, Windows apps set to
.NET Framework (`v4.0`), Flex Consumption Function Apps, and apps whose settings can't be read (e.g. `az` isn't signed
in) are deployed as they are; the log says why.

## Azure Static Web Apps

Blazor WebAssembly apps can be deployed to a Static Web App without Node or the SWA CLI: Pubwiz does what `swa deploy`
does. It gets the app's deployment token from `az`, downloads Microsoft's uploader (StaticSitesClient, checked against
its published SHA-256 hash and shared with the SWA CLI in `~/.swa/deploy`), and uploads the site's files. When the app
has no `staticwebapp.config.json`, one is added so that the app's routes work when opened directly. Set
`PubwizStaticWebAppEnvironment` to deploy a preview environment instead of production. In CI without `az`, set
`PubwizAzureAuthentication` to `DeploymentToken` and pass the token in `PUBWIZ_PASSWORD`.

## web.config transforms

Publishing runs `dotnet publish`, so the .NET SDK applies your `web.config` transforms as usual: `web.<Configuration>.config`, `web.<Profile>.config`, `web.<Environment>.config`, then the profile's `.transform` file.

To preview the result without publishing, run:
```bash
dotnet pubwiz transform --configuration Release --print
```

## Contributing

Issues and pull requests are welcome. To build and test:

```bash
dotnet build Pubwiz.slnx
dotnet test --solution Pubwiz.slnx
```

| Project | Contents |
|---|---|
| [`src/Pubwiz.Tool`](src/Pubwiz.Tool) | The `dotnet pubwiz` command line app: the wizard, prompts and live dashboard ([Spectre.Console](https://spectreconsole.net)) |
| [`src/Pubwiz.Core`](src/Pubwiz.Core) | The publishing logic, organized along a publish ([layout guide](src/Pubwiz.Core/README.md)) |
| [`src/Pubwiz.WebDeploy`](src/Pubwiz.WebDeploy) | A cross-platform Web Deploy client, published as its own package |
| [`tests`](tests) | Unit and integration tests (xUnit v3) |

The [Core layout guide](src/Pubwiz.Core/README.md) walks through how a publish flows through the code and how to add a new target.

## License

Pubwiz is free and unencumbered software released into the public domain. See [LICENSE](LICENSE).
