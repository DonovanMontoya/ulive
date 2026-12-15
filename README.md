# ulive and uslot

Two tools for running many coding agents on one Unity project.

- **`ulive`** is the main one. Every agent works on the project you have open, through the
  one Editor you are watching. There are no project copies.
- **`uslot`** gives an agent a private clone with its own headless Editor. Use it only for
  work that would take the Editor away from you, such as a long test run.

Both are single Python files with no dependencies, and neither depends on which version
control the project uses. `ulive` needs `uslot` next to it.

## Install

```sh
git clone <this repository> ~/tools/ulive
ln -s ~/tools/ulive/ulive ~/tools/ulive/uslot /usr/local/bin/
```

Then copy `Editor/AgentsPanel.cs` into the Unity project if you want the panel.

## ulive

### How it works

- An agent that wants to change a file takes it with `ulive edit`. The file is copied to
  the agent's area, `<project>/Library/AgentWork/agents/<name>/files/`, and the agent edits
  it there. That area holds only the files the agent changed, so it is kilobytes, it sits
  inside `Library` where no version control looks, and it is deleted when the work lands.
- `ulive check` compiles the project with the agent's files laid over it, using the
  Editor's own compiler but no Editor. It reports only the errors the agent's change adds,
  so a project that is already mid-edit by someone else does not block it.
- `ulive land` merges the agent's files into the project three ways, compiles the merged
  result, writes it, and asks the Editor to refresh. Landings that arrive together are
  merged on top of each other, compiled once and written as one batch, so twelve agents
  landing at once cost one reload. An agent whose files add a compile error is refused
  and the rest of the batch still lands.
- Landings wait while you hold them (`ulive hold`, or the panel), while the game is
  playing, and while a batch build or test run has the project. They queue, and land as
  one batch afterwards.
- Scenes and prefabs are not edited as files. Agents change them with `ulive do`, which
  runs a command in the live Editor. One Editor hands out every object id, so two agents
  can add objects to the same open scene.
- `ulive hot` swaps the body of a running `[MethodReload]` method during Play mode with no
  reload and no lost state.

### Use

```sh
cd ~/projects/MyGame
ulive join fix-save-bug --note "save file corrupts on quit"
f=$(ulive edit fix-save-bug Assets/Scripts/SaveSystem.cs)   # prints the file to edit
# ...edit "$f"...
ulive check fix-save-bug        # compile without an Editor
ulive land fix-save-bug --wait  # merge, compile, write, one Editor refresh
```

Set `ULIVE_AGENT` to leave the name out. Outside the project folder pass `--project`.

| Command | What it does |
| --- | --- |
| `join NAME [--note TEXT]` | Start an agent, or resume one. |
| `edit NAME PATH...` | Take files to change and print where to edit them. A path that does not exist yet is a new file. Scenes and prefabs are refused unless `--offline`. |
| `mv NAME SRC DST`, `rm NAME PATH...` | Move (keeping the `.meta`, so the GUID) or delete at landing. |
| `diff NAME [-p]` | What the agent would land. |
| `check NAME` | Compile the project plus the agent's files. Exit 1 on new errors. |
| `land NAME [--wait] [--keep]` | Merge and write. Exit 1: adds compile errors. Exit 2: overlapping edits. Exit 3: touches something another agent leased. When landings are held it is checked, queued and exits 0; with `--wait` it stays until the batch lands and returns the real result. |
| `sync NAME` | Pull the project's newer version into the agent's files, with conflict markers where edits overlap. Exit 2 when it left markers to resolve. |
| `hot NAME PATH` | During Play mode, write one file and apply its `[MethodReload]` methods to the running game. |
| `lease NAME RESOURCE...` | Reserve a file, or part of a scene: `Assets/Main.unity#/Enemies`. Overlapping leases are refused. |
| `do NAME -- ARGS` | Run `unity command ARGS` in the live Editor, waiting out a reload. Agents get a fixed list: `gameobject`, `component`, `script attach`, reading the scene, assets, console and Editor status, and `capture`. Everything else is refused unless `--allow`, including commands that take the Editor from everyone (Play mode, opening or saving a scene, builds, tests, quit, recompile) and commands that write files outside the merge. If the Editor drops a command while reloading, a read is sent again; a change is not, and `do` exits 75 and tells the agent to look before repeating it. Any other failure keeps the Editor's own exit code. |
| `hold`, `release`, `flush` | Queue landings; land everything queued as one batch. |
| `ls [-v]`, `log` | Who is working, on what, and what landed from whom. |
| `drop NAME`, `gc` | Throw an agent's work away; remove idle agents that have nothing unlanded. |

### The Agents panel

Copy `Editor/AgentsPanel.cs` into any `Editor` folder of the project, then open
**Window > Agents**. It lists each agent with its changes, has a **Hold landings** toggle
and a **Land queued now** button, stops the Editor from reloading scripts in the middle of
a Play session, and lands queued work when Play mode ends. It is optional: without it the
queue is flushed by `ulive release`, `ulive flush`, or the next landing.

![The Agents panel with eleven agents queued behind a hold and one still working](docs/panel-queued.png)

### What to tell agents

```
You share one Unity project and one Editor with other agents and a person.
1. `ulive join <task-name>`. Read and search the project folder, but never write in it.
2. To change a file run `ulive edit <task-name> <path>` and edit the path it prints.
3. After script edits run `ulive check <task-name>` and fix every error it prints.
4. For scenes and prefabs: `ulive lease <task-name> "<scene path>#/<object path>"`, then
   change them with `ulive do <task-name> -- <unity command>`. If the lease is refused,
   another agent has that part: work elsewhere or wait. If a `do` exits 75 the Editor
   dropped it while reloading: check whether the change is there, then run it again.
5. To finish run `ulive land <task-name> --wait` and read its exit code. On exit 2 run
   `ulive sync`, fix the markers, and land again. On exit 1 fix the errors it prints. If
   it says "queued", keep waiting: the person is holding landings or playing the game,
   and the result comes when the batch lands.
6. A new script's type exists in the Editor only after its landing has reloaded. Land
   first, then `ulive join` again and attach it.
7. Type the full `ulive` command every time. A prefix kept in a shell variable is not
   split into words by zsh.
```

### Measured

On a MacBook Pro (M4 Max), Unity 6000.6.10f1, headless Editor, small test project unless noted:

| | |
| --- | --- |
| 12 agents land at the same moment (3 edit one shared file, 1 is broken, 1 conflicts) | 10.6 s, 1 reload; 10 landed in two batches, the broken one and the conflicting one were refused |
| 12 agents land while landings are held | 5.6 s, 0 reloads; release lands them as one batch with 1 reload |
| 12 agents land during Play mode | 0 reloads while playing; 1 on exit |
| An API rename and a stale caller of the old name, both queued | the rename landed, the caller was refused with the compiler's error |
| `ulive hot` on a running method | applied, statics kept, 0 reloads (1.6 s including the compile check) |
| 60 scene commands from 12 agents at once | 0.4 s, all object ids unique |
| `ulive check` on a 14 GB project (six assemblies, before and after) | 3.4 s |
| 12 separate coding agents on that 14 GB project, Editor open on screen, landings held for 2 minutes: each adds a script and edits one shared file, two of them edit the same line, four then build scene objects | 2 reloads for all twelve (about 3 s each). The hold was released with 11 queued: 10 landed as one batch, the twelfth landed 2 s later inside the same refresh, and the agent that lost the planned conflict landed 7 s after that with the second reload. 12 of 12 landed, 13 lines of the shared file merged, 4 scene objects built by four agents in the same minute with their new scripts attached. One scene command was dropped by the Editor after a landing and repeated by the agent. |

### Limits

- **Two trials in a windowed Editor, both on one 14 GB project.** Landings, a held batch,
  a Play-mode batch, scene commands, the panel, and twelve agents at once all worked, one
  reload per batch. The twelve-agent run used throwaway scripts and an unsaved scene, not
  real feature work, and nobody was playing the game during it. A windowed Editor also
  refreshes by itself when it regains focus, which can add a reload if other tools write
  into the project directly.
- **A conflict costs a second reload.** The agent that loses a merge lands after the
  batch, so its fix reloads the Editor again. Hold landings until it is done to avoid that.
- **Start the Editor from the Hub or with `open`.** An Editor started as a child of a
  background shell came up but never processed commands.
- **Nothing runs tests before landing.** Landed code is merged and compile-checked, not
  tested. Running tests on unlanded work needs a `uslot` and is not wired up.
- **Refused work stays until someone deals with it.** It is listed by `ulive ls -v` and in
  the panel with the reason, under the same `Library/AgentWork` folder.
- **The panel's "No reloads while playing" is on by default** and also defers your own
  script edits until Play mode ends.
- **Editor commands still run one at a time.** That is how Unity's command server works.
  Short commands take a few milliseconds each, so twelve agents interleave well; one long
  command (a build, a test run, Play mode) makes the others wait. Send those to a `uslot`.
- **Leases are advisory.** `ulive do` does not parse commands to enforce them.
- **Undo is shared.** Agents' scene commands and yours go on the same Undo stack.
- **Scene changes live in the open scene until someone saves it.**
- **The compile check replays the Editor's last compile settings.** It sees new, changed,
  moved and deleted scripts. It does not see a new assembly definition, changed references
  or defines until an Editor has compiled them.
- **Unity 7 is not covered by the compile check yet.** Unity 7 builds scripts with MSBuild,
  so there are no compiler argument files to replay; `ulive` says so and lands without the
  check. Everything else was tested on the 7000.0.0b1 Editor by hand, not through `ulive`.
- Deleting `Library` deletes unlanded agent work with it. `Library/AgentWork/config.json`
  records where `ulive` is installed, for the panel; rerun `ulive join` after moving it.
- macOS and Linux. Windows is untested.

## uslot

A slot is a private copy-on-write clone of the project with its warm `Library`. It costs
seconds and almost no disk on APFS, btrfs or XFS; elsewhere it is a full copy. Slots live
in `~/.uslot` (`USLOT_HOME`), are listed by `uslot ls`, and are deleted by `uslot rm`.
When the project is a Unity Version Control (Plastic SCM) workspace, the slot is a real
workspace of its own on the same changeset.

```sh
uslot new run-tests             # about 10 s for a 14 GB project
cd "$(uslot path -s run-tests)"
uslot compile                   # compile changed assemblies, no Editor
uslot exec -- command test run --mode play     # in the slot's own headless Editor
uslot sync && uslot submit      # three-way merge back into the main project
uslot rm
```

| Command | What it does |
| --- | --- |
| `new NAME [--mount DIR:REL]` | Create a slot. `--mount` symlinks an outside folder into it. |
| `adopt PATH` | Make an existing checkout a slot by cloning the main project's `Library` into it. |
| `compile [--all] [-a NAME]` | Compile scripts with the Editor's own compiler and analyzers. |
| `exec -- ARGS` | Run `unity ARGS` against the slot's Editor, starting it if needed. |
| `editor start\|stop\|status` | Control the slot's headless Editor. |
| `diff [-p]`, `sync`, `submit`, `resolve` | See, merge and deliver the slot's changes. `submit` is refused if the slot is behind, does not compile, has conflict markers, or touches a claimed path. |
| `claim PATH...`, `release` | Reserve scenes or prefabs across slots. |
| `log [--paths]` | What each slot delivered, for grouping a check-in. |
| `ls`, `path`, `env`, `rm`, `doctor` | Housekeeping. |

Slot limits:

- **Editors are the scarce resource.** Unity's Editor terms (section 2.8, read 2026-12-14)
  allow three concurrent Editors per seat on one computer, and section 2.5 puts automated
  and agent-driven headless use under Unity Build Server, which Unity Personal does not
  include. Check what your licence allows. The pool defaults to two headless Editors;
  `USLOT_MAX_EDITORS` changes it.
- **Scenes and prefabs are single-writer across slots.** Two Editors on identical clones
  give new objects the same file ids, so two slots adding objects to one scene cannot be
  merged. Claim them, or do scene work through `ulive` instead.
- Perforce and Unity Version Control check-in are left to you: `submit` writes files into
  the workspace and `uslot log --paths` lists them. Lock integration is not implemented.

## Requirements

- Python 3.8+ and the Unity Editor version the project uses, installed through the Hub.
- `diff3` or `git` on PATH for text merges. Asset merges use the Editor's `UnityYAMLMerge`.
- For `ulive do`, `ulive hot`, the refresh after a landing, and `uslot exec`: the `unity`
  CLI and the `com.unity.pipeline` package in the project. Without them `ulive` still
  checks, merges and writes; the Editor picks the files up on its next refresh.
