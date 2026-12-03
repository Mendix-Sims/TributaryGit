<p align="center">
  <img src="build/resources/_common/icons/tributarygit.png" width="128" height="128" alt="TributaryGit icon">
</p>

<h1 align="center">TributaryGit</h1>

<p align="center"><b>A Git client that understands Mendix apps.</b><br>
Windows · macOS · Linux — free and open source (MIT).</p>

---

## Contents

- [Why "TributaryGit"?](#why-tributarygit)
- [Getting started](#getting-started)
- [Features](#features)
  - [Mendix integration](#mendix-integration)
  - [Commit history and graph](#commit-history-and-graph)
  - [Changes, staging and committing](#changes-staging-and-committing)
  - [Diffs](#diffs)
  - [Branches, merging and history editing](#branches-merging-and-history-editing)
  - [Remotes and collaboration](#remotes-and-collaboration)
  - [Productivity tools](#productivity-tools)
  - [AI commit messages](#ai-commit-messages)
  - [Look and feel](#look-and-feel)
- [Working safely with Studio Pro](#working-safely-with-studio-pro)
- [Security](#security)
- [Configuration reference](#configuration-reference)
- [Development](#development)
- [Status and limitations](#status-and-limitations)
- [Credits and license](#credits-and-license)

---

## Why "TributaryGit"?

A **tributary** is a stream that flows into a larger river. That is exactly what a merge is: branches of work
flowing back into the main line of an app. The icon draws the same idea — three streams of different strength
joining at one confluence point and continuing as a single river.

The name is also a promise about scope: TributaryGit does not replace Studio Pro's version control. It runs
*alongside* it and makes the history of a Mendix app readable — which documents changed, what exactly changed in
them, and how the branches flowed together.

---

## Getting started

### Requirements

| What | Why |
|---|---|
| [Git](https://git-scm.com/) 2.25.1 or newer | TributaryGit drives the Git you have installed. On Windows use Git for Windows (MSYS Git is not supported). |
| [.NET 10 SDK](https://dotnet.microsoft.com/download) | Only to build from source. |
| `git config core.longpaths true` (Windows) | Mendix apps contain very long paths (`node_modules` inside JavaScript actions). Studio Pro sets this for repos it clones. |

### Install

Download the file for your system from the [latest release](https://github.com/Mendix-Sims/TributaryGit-releases/releases/latest)
(no GitHub account needed).

#### Windows

Extract the whole `tributarygit_<version>.win-x64.zip` (or `win-arm64`) and run `TributaryGit\TributaryGit.exe`.
The exe needs the DLLs next to it (`libSkiaSharp.dll`, `libHarfBuzzSharp.dll`, `av_libglesv2.dll`, `e_sqlite3.dll`,
`libonigwrap.dll`): copy the whole folder, never just the `.exe`. If files are missing, TributaryGit says which ones
instead of starting. Until releases are signed, SmartScreen shows "Unknown publisher": choose **More info → Run anyway**.

#### macOS

Unzip `tributarygit_<version>.osx-arm64.zip` (Apple Silicon) or `osx-x64.zip` (Intel) and move `TributaryGit.app` to
*Applications*. Until releases are notarized, open it the first time with right-click → **Open** (or *System Settings →
Privacy & Security → Open Anyway*).

#### Linux

Needs glibc 2.34 or newer (Ubuntu 22.04+, Debian 12+, Fedora 35+, RHEL 9+) and Git 2.25.1+. Pick **amd64 / x86_64**
for normal PCs and **arm64 / aarch64** for ARM machines (`uname -m` tells you which).

Ubuntu / Debian — `.deb` (installs the dependencies and adds TributaryGit to the app menu):

```sh
sudo apt install ./tributarygit_<version>-1_amd64.deb
tributarygit
```

Fedora / RHEL — `.rpm`:

```sh
sudo dnf install ./tributarygit-<version>-1.x86_64.rpm
tributarygit
```

Any distribution, without installing — AppImage:

```sh
chmod +x tributarygit-<version>.linux.amd64.AppImage
./tributarygit-<version>.linux.amd64.AppImage
```

If the AppImage reports a FUSE error, install `libfuse2` (`libfuse2t64` on Ubuntu 24.04) or run it with
`--appimage-extract-and-run`. If ICU is missing, install `libicu` (e.g. `libicu70` on Ubuntu 22.04). To check a
download, run `sha256sum -c SHA256SUMS --ignore-missing` in the download folder.

#### First start

Open a repository with **Open Local Repository** (or drag a folder onto the window), or pass a path on the command
line.

### Build from source

```sh
git clone --recurse-submodules <this repository>
dotnet run --project src/TributaryGit.csproj
```

### Sign in to Mendix Team Server

There is no separate login screen — Git asks the first time it talks to Team Server:

1. In the Mendix Portal create a **personal access token** (avatar → *User Settings* → *Personal Access Tokens*)
   with the **Model Repository** read and write scopes. Copy it — it is shown only once.
2. In TributaryGit open a Team Server app and click **Fetch**.
3. In the *Git Credential Manager* window enter your **Mendix e-mail** as user name and the **token** as password.

Windows remembers it for every Mendix app. If you see *"Cannot prompt because user interactivity has been
disabled"*, TributaryGit was started from a shell that disables prompts — start it from the Start menu, Explorer or a
shortcut instead.

---

## Features

### Mendix integration

TributaryGit recognises a repository as a Mendix app when it contains an `.mpr` file and reads the model directly —
the `.mpr` index (SQLite) and the `mprcontents/*.mxunit` documents (BSON) — without Studio Pro.

| Feature | How to use it |
|---|---|
| **App badge** | The toolbar shows **Mendix x.y.z** (Studio Pro version). Hover for app name, MPR format (v1/v2) and App ID. |
| **Badge menu** | *Open in Studio Pro* (via the Mendix version selector), *Open app in Mendix Portal*, *Copy App ID*, *Sync Studio Pro metadata notes to remote*, *Re-read Mendix app info*. |
| **Model changes per commit** | Select a commit: the **MODEL** section lists every document it changed — *Added microflow `ACT_X` in `MyModule`*, *Moved*, *Modified*, *Deleted*. Read from Studio Pro's commit metadata (`refs/notes/mx_metadata`); for commits made outside Studio Pro the list is computed from the model itself and labelled as such. |
| **Studio Pro-style model diff** | Click a model document in any change list. Instead of "binary file" you get Studio Pro's two tables: **Element / Change** (e.g. *Data view 'testDataDetailView' — Modified*, *Combo box 'comboBox1' — Added*) and, for the selected element, **Property / Original / New** (e.g. *Content › Template › English, United States: `Description: {1}` → `Descriptions: {1}`*). Pluggable-widget settings use their real captions; pointers show the name of what they point to. |
| ↳ *Show purely visual changes* | Like Studio Pro: position/size-only changes (microflow layout) are hidden until you tick it. |
| ↳ *Raw* | Switches to a readable line diff of the whole document. |
| **`.mpr` diff** | Shows the Studio Pro version, format and a one-line-per-document list of what changed. |
| **Readable change lists** | Model documents are grouped as **Model › module › document** (`Page 'Popup2'`) instead of `mprcontents/05/18/<guid>.mxunit`. Other files get a tag: *Java*, *JavaScript action*, *Theme*, *Widget*, *Widget source*, *Library*, *Resource*, *Model index*. |
| **Guard rails** | Merge, rebase, interactive rebase, cherry-pick, pull, reset and discard show a warning when model files are involved — model conflicts can only be resolved in Studio Pro. |
| **Studio Pro metadata on commit** *(experimental)* | Tick **Studio Pro metadata** under the commit message (remembered per repository). TributaryGit writes the same note Studio Pro writes — version, MPR format, model changes — so the commit shows its Mendix version in the Portal. |
| **Sync notes on push** | When metadata is on, **Push** also syncs `refs/notes/mx_metadata` with Team Server (fetch → merge, keeping local notes on conflict → push). Also available from the badge menu. |
| **Add metadata to an existing commit** | Right-click a commit → **Add Studio Pro metadata** — for commits pushed without it (the Portal shows no version). Then sync the notes. |

### Commit history and graph

- **Visual commit graph** with coloured lanes; HEAD is a ring, regular commits are solid dots.
- **Collapsible merges** — merge commits are a ring with a chevron. **Click** it to collapse the branch it merged
  (chevron turns right); click again to expand.
- **Interactive merge preview** — **hover** a merge node for a scrollable mini-graph of every commit between the merge
  and its merge base, with refs, avatars and dates. Expand nested merges inside the preview, click any commit to
  jump to it.
- **Commit details** — author/committer, SHA, parents, refs, message, the Mendix **MODEL** section, the changed files
  (with status badges and file-type icons) and a file tree of the whole revision.
- **Search commits** by SHA, author, message, file path or content; **filter** the graph by branches/tags;
  first-parent mode; highlight options.
- **File history** and **blame** for any file; **revision compare** between any two commits or branches.

### Changes, staging and committing

- **Unstaged / Staged** lists as a **folder tree** (default), list or grid — status badge, file-type icon, name; text
  **Stage** / **Unstage** buttons plus *stage all* / *unstage all*.
- Stage, unstage or discard **whole files, selected lines or hunks** from the diff view.
- **Amend**, **sign-off**, **no-verify**, reset author; commit templates and recent messages.
- **Conventional commit helper** (with per-repository custom types) and **AI commit messages** (see below).
- **Stashes** — stash all or selected changes, include untracked, apply, pop, drop, view.
- **Assume-unchanged** management and untracked-file toggle.

### Diffs

- Unified or **side-by-side** text diff with syntax highlighting, word-level highlights, whitespace / CR options,
  full-file view and hunk navigation.
- **Image diff** — side-by-side, swipe and blend.
- **Git LFS** objects, submodule changes, binary sizes.
- **Mendix model diff** — see [Mendix integration](#mendix-integration).
- Open any diff in your external **diff/merge tool**.

### Branches, merging and history editing

- Create, checkout, rename, delete, compare and track branches; **pinned branches**; checkout detached commits.
- **Merge** (with fast-forward / no-ff / squash options), **rebase**, **interactive rebase** (reorder, squash, fixup,
  reword, drop), **cherry-pick**, **revert**, **reset** (soft / mixed / merge / keep / hard).
- **Conflict resolution** — built-in conflict editor (*use mine / theirs / both*), or your external merge tool.
  *For Mendix model files use Studio Pro.*
- **Tags** — create (annotated or lightweight), push, delete.
- **Git-Flow** — feature / release / hotfix start and finish.
- **Bisect** — mark good/bad, step through commits.
- **Archive** and **save as patch / apply patch**.

### Remotes and collaboration

- Clone, **Fetch** (with auto-fetch), **Pull** (merge or rebase), **Push** (with tags, force-with-lease, submodule
  check, tracking).
- Multiple remotes; **SSH key per remote**; HTTP proxy per repository.
- **Submodules** and **worktrees** management.
- **Create pull request** links for GitHub, GitLab, Gitea, Gitee, Bitbucket and more.
- **Issue links** — turn ticket ids in commit messages (e.g. `FABS-1978`) into links via issue-tracker rules.

### Productivity tools

- **Workspaces** — groups of repositories you open together.
- **Custom actions** — run your own scripts on a repository, commit, branch, tag, remote or file, with input controls.
- **Open with external tools** — VS Code, VS Code Insiders, VSCodium, Cursor, Sublime Text, Zed, Visual Studio and
  JetBrains IDEs; open a terminal or file explorer at the repository.
- **Git command log** — every Git command TributaryGit ran, with its output.
- **Statistics** — commit activity and top authors.
- **Command palettes** and keyboard shortcuts for common actions (checkout, merge, open repository…).

### AI commit messages

One optional AI feature: **generate a commit message** from your staged changes. The model reads the diff of each
staged file (through a tool call) and writes a conventional-commit message, which you can edit before committing.
Trigger it from the **AI button** in the commit-message toolbar or by right-clicking selected changes.

Configure a provider under *Preferences → AI*. Any **OpenAI-compatible** service works. For Claude:

| Field | Value |
|---|---|
| Server | `https://api.anthropic.com/v1/` |
| API Key | a key from the [Claude Console](https://platform.claude.com/settings/keys) (not a claude.ai subscription) |
| Model | `claude-opus-5-5`, or `claude-sonnet-5-5` for lower cost |
| Reasoning Effort Level | *unspecified* |

Notes:
- **Diffs of your staged files are sent to the provider.** Check your organisation's and your client's policies
  before using it on client code.
- Model files are binary to Git, so the AI sees Java/JavaScript/theme/widget changes, not model changes.
- Anthropic's OpenAI-compatible endpoint is intended for testing rather than long-term production use; a native
  Claude provider is planned.
- *Additional Prompt* lets you add rules (e.g. "- always mention the ticket number").
- API keys can be stored in the operating system's **keychain** instead of the settings file.

### Look and feel

- Dark and light themes that **follow the system setting**; selectable in *Preferences → Appearance*.
- **Fluent UI** outline icons, labelled toolbar (Fetch, Pull, Push, Stash, Patch, Branch, Git-Flow, LFS, Bisect,
  Actions, Cleanup).
- **Initials avatars** on coloured squares (or real avatars where available), flat **status badges** (M, +, −, →, ?),
  file-type icons (`#` stylesheets, code, images, packages, the blue **mx** tile for Mendix model files).
- Title-case headers, gray row selection, underlined active tab.
- User interface in 17 languages (new Mendix-specific texts are English for now).

---

## Working safely with Studio Pro

Mendix model files cannot be merged by Git. These habits prevent half-applied changes:

1. **Close the app in Studio Pro before** merging, rebasing, pulling with conflicts, aborting a merge, resetting or
   discarding model changes. If Studio Pro has the app open while Git rewrites the model, it may save its own version
   in the middle — and *Abort* then keeps those files, because to Git they look like your own edits.
2. **Resolve model conflicts in Studio Pro** (*Version Control › Merge*). Use TributaryGit's conflict editor only for
   Java, JavaScript, theme and other text files.
3. **Commit from Studio Pro when you change the model**, or tick *Studio Pro metadata* in TributaryGit so Team Server
   gets the same commit metadata.
4. **Never rebase commits that are already on Team Server.**

If a merge was aborted while Studio Pro had the app open and model changes remain: close the app in Studio Pro
(don't save), then *Discard all* in TributaryGit (including the new untracked model files), and reopen the app.

---

## Security

Repository content — model files, `.git/config`, remote names, file paths — is treated as untrusted:

- The model-file (BSON) reader bounds-checks every read and limits nesting depth, so a corrupt or crafted file cannot
  crash the app; unreadable model data falls back to the normal binary view.
- Remote names and commit ids are validated before they reach Git (no argument injection such as
  `--upload-pack=…`).
- Paths with line breaks are rejected by the blob reader; only files with exactly the `.mpr` extension are opened in
  Studio Pro; the App ID must be a real GUID before it is used in a Portal URL.
- The `.mpr` is always read from a temporary copy in read-only mode, never in place.
- No update check or telemetry contacts any server. Avatars may be fetched from Gravatar/GitHub (hashed e-mail).
- Single-instance messaging is restricted to the current Windows user; AI API keys can live in the OS keychain.
- Dependencies are checked for known vulnerabilities (`dotnet list package --vulnerable --include-transitive`).

---

## Configuration reference

### Data storage

| OS | Folder |
|---|---|
| Windows | `%APPDATA%\TributaryGit` |
| Linux | `${XDG_CONFIG_HOME}/TributaryGit` (preferences) and `${XDG_CACHE_HOME}/TributaryGit` (avatars, logs) |
| macOS | `~/Library/Application Support/TributaryGit` |

### Command line

```
<TRIBUTARYGIT_EXEC> <DIR>                     // open a repository (in the running instance if there is one)
<TRIBUTARYGIT_EXEC> --history <FILE_OR_DIR>   // show the history of a file or folder
<TRIBUTARYGIT_EXEC> --blame <FILE_PATH>       // blame a file (HEAD version)
```

### External editors

Editors are detected automatically. For portable installs, add `external_editors.json` to the data folder:

```json
{
    "tools": { "Visual Studio Code": "D:\\VSCode\\Code.exe" },
    "excludes": [ "Visual Studio Community 2019" ]
}
```

Installing JetBrains Toolbox lets TributaryGit find JetBrains IDEs.

### Conventional commit types

Per repository: create a JSON file such as

```json
[
  { "Name": "New Feature", "Type": "Feature", "Description": "Adding a new feature", "PrefillShortDesc": "" },
  { "Name": "Bug Fixes", "Type": "Fix", "Description": "Fixing a bug" }
]
```

and select it under *Repository Configure → Git → Conventional Commit Types*.

### Updates

TributaryGit checks the public [TributaryGit-releases](https://github.com/Mendix-Sims/TributaryGit-releases) repository
at startup (*Preferences → Check for updates on startup*) and from *Check for Updates*. When a newer version exists:

- **Install and Restart** (Windows zip folder, macOS `.app`, Linux AppImage): downloads the file for your system, checks
  it against the release's `SHA256SUMS`, replaces the installed copy and restarts. Nothing is changed if any step fails.
  The previous files are removed on the next start.
- **Download** opens the release page, for `.deb`/`.rpm` installs or folders TributaryGit can't write to (e.g. Program Files).
- **Skip This Version** stops the reminder for that release.

---

## Development

### Build

```sh
git submodule update --init          # depends/AvaloniaEdit
dotnet build
dotnet run --project src/TributaryGit.csproj
```

Release (native AOT) build: `dotnet publish src/TributaryGit.csproj -c Release -r win-x64` (requires the Visual Studio
C++ build tools; `vswhere.exe` must be on `PATH`).

### Tests

```sh
dotnet test tests/TributaryGit.Tests/TributaryGit.Tests.csproj
```

The suite covers the security hardening (malformed/malicious model files, argument injection, protocol desync),
the Mendix logic (BSON parsing, Studio Pro note round-trips for v9 and v10+, model-change rules, structured diff,
metadata for existing commits) and UI logic (merge collapse, Model › module tree).

Optional real-data checks against local Mendix apps (read-only):

```sh
TRIBUTARYGIT_MENDIX_APPS="C:\Users\me\Mendix" dotnet test tests/TributaryGit.Tests/TributaryGit.Tests.csproj
```

They compare the computed model changes with Studio Pro's own metadata (≥ 85 % must match) and parse every model
document of real apps.

### CI checks

`dotnet format --verify-no-changes`, the localization check (`build/scripts/localization-check.js`), Release build,
tests, and native publish for Windows, macOS and Linux (`.github/workflows`).

### Releases and code signing

Pushing a `v*` tag builds, packages and publishes a GitHub release (`.github/workflows/release.yml`). Signing switches
on by itself for each platform once its repository secrets exist (Settings → Secrets and variables → Actions); without
them the release is published unsigned, with a warning in the run.

The source repository is private, so the release is also copied to the public
[TributaryGit-releases](https://github.com/Mendix-Sims/TributaryGit-releases) repository, which is where downloads and
in-app updates come from. This needs the secret `RELEASES_REPO_TOKEN`: a fine-grained personal access token with
**Contents: read and write** on `Mendix-Sims/TributaryGit-releases` only.

| Platform | Secrets | Result |
|---|---|---|
| Windows: Azure Artifact Signing (preferred) | `AZURE_TENANT_ID`, `AZURE_CLIENT_ID`, `AZURE_CLIENT_SECRET`, `AZURE_SIGNING_ENDPOINT` (e.g. `https://weu.codesigning.azure.net/`), `AZURE_SIGNING_ACCOUNT`, `AZURE_SIGNING_PROFILE` | `TributaryGit.exe` and its DLLs are signed and timestamped; Windows shows the verified publisher instead of "Unknown publisher" |
| Windows: certificate file (alternative) | `WINDOWS_CERT_PFX_BASE64`, `WINDOWS_CERT_PASSWORD` | Same, with an OV/EV code-signing certificate exported as `.pfx` |
| macOS | `MACOS_CERT_P12_BASE64`, `MACOS_CERT_PASSWORD`, `MACOS_SIGN_IDENTITY` (e.g. `Developer ID Application: Name (TEAMID)`), plus `APPLE_ID`, `APPLE_TEAM_ID`, `APPLE_APP_PASSWORD` for notarization | Signed with the hardened runtime, notarized and stapled: opens without the Gatekeeper warning |
| Linux | `GPG_PRIVATE_KEY`, `GPG_PASSPHRASE` | `SHA256SUMS` is published with every release; with a key it also gets a `SHA256SUMS.asc` signature |

Encode certificate files for a secret with `base64 -w0 cert.pfx` (Linux), `base64 -i cert.p12` (macOS) or
`[Convert]::ToBase64String([IO.File]::ReadAllBytes("cert.pfx"))` (PowerShell). The Azure app registration needs the
**Artifact Signing Certificate Profile Signer** role on the certificate profile.

### Project layout

| Path | What |
|---|---|
| `src/Mendix/` | Mendix layer: model reader (`MprReader`, `Bson`), model diff and Studio Pro notes, structured diff, guard rails |
| `src/ViewModels`, `src/Views` | UI (Avalonia, MVVM) |
| `src/Commands` | Wrappers around Git commands |
| `src/Resources` | Themes, styles, icons, locales |
| `tests/TributaryGit.Tests` | xUnit tests |
| `depends/AvaloniaEdit` | Text editor component (submodule) |

---

## Status and limitations

TributaryGit is a prototype. The Mendix features are built on Studio Pro's undocumented file and metadata formats,
verified against real apps (Studio Pro 9.24, 10.18–10.24 and 11.12): computed model-change lists match Studio Pro's
own metadata on about 91 % of recent commits. Writing metadata is therefore marked **experimental**.

- Mendix does not support repositories committed to by third-party tools. Use commit/push on Team Server apps at your
  own judgement; resolve model conflicts in Studio Pro.
- Releases are unsigned until the signing secrets are configured (see [Releases and code signing](#releases-and-code-signing)); until then Windows shows "Unknown publisher" and macOS Gatekeeper warns.
- Linux needs glibc 2.34 or newer (Ubuntu 22.04+, Debian 12+, Fedora 35+, RHEL 9+) and is tested less than Windows.

---

## Credits and license

- **[Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons)** (MIT) — all icons in the UI.
- Other components are listed in [THIRD-PARTY-LICENSES.md](THIRD-PARTY-LICENSES.md).

TributaryGit is licensed under the [MIT License](LICENSE).

*Mendix and Studio Pro are trademarks of Mendix Technology B.V. (Siemens). TributaryGit is an independent project and
is not affiliated with or endorsed by Mendix or Siemens.*
