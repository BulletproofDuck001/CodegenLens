# Unity Codegen Explorer

Inspect the C# source, generated IL2CPP C++ and native instructions of a method in a completed Android ARM64 or Windows x86-64 build. Click a line in any pane to follow its matches in the other two.

The [code walkthrough](Documentation~/index.md) follows one C# statement through all three panes and explains each Editor source file.

## Install locally

Use **Unity 2020.3.49f1 or later** with the build support module for your IL2CPP target. In Package Manager, choose **Install package from disk** and select [package.json](package.json). Unity resolves Mono.Cecil and IMGUI through the package manifest. The explorer uses the Editor's bundled Roslyn parser.

| Target | Requirements for native inspection |
| --- | --- |
| [Android ARM64](#arm64-inputs) | Android NDK. Unity 2020.3 and 2021.3 need a newer NDK for inspection. |
| [Windows x86-64](#windows-x86-64-inputs) | Windows Editor and Visual Studio with the x64 C++ tools and DIA SDK. Windows Build Support (IL2CPP) is needed to produce a player. |

The Windows reader uses Unity's Bee build layout. Windows 32-bit, Windows ARM64 and Mono player builds are unsupported. Unity 6000.3.27f2 and 6000.7.0f1 were tested as Windows Editors reading builds made with 6000.3.27f2.

## Inspect a method

**The explorer reads build artifacts only from the open project's `Library` directory.** You don't need an APK, AAB or Windows player executable.

1. Set the active player target and choose IL2CPP. For Windows, select Intel 64-bit. For Android, enable ARM64.
2. Open **Window → Analysis → Unity Codegen Explorer**. On Windows, **Target** defaults to Windows x86-64 when the active target is Windows 64-bit and to Android ARM64 otherwise. This selector changes which platform's artifacts you inspect. The assembly list and C# declarations still use the active player target's defines.
3. If you already have a mapped build, skip to step 4. Otherwise, open **Source map** in the top bar, check **Enable EmitSourceMapping** and build the player. This generates the [source mappings](#enable-c-line-highlighting) needed for C# highlighting.
4. Choose a player assembly, C# file and method or property accessor. The left pane shows the source with its original line numbers.
5. Click the code, line number or instruction address. Related rows scroll into view. Click the same row again to clear all highlights.

The **C++** header lets you choose a generated IL2CPP body or generic specialization. When a method has multiple native copies, click **N locations** in the **ARM64** or **x86-64** header to compare them. In narrow panes the button shows just the layers icon and the count.

- **Standalone function** shows the method compiled separately. The explorer selects it first when available.
- **Inlined into callers** lists functions that contain the method's instructions. **Via** identifies an intermediate caller when the compiler inlined more than one level.

Each row shows the address and instruction count. On x86-64, unopened locations show their size in bytes until the explorer disassembles them. The explorer caches each location while you browse the method. If one fails to load, you can still choose another. Use the arrow keys and **Enter** to switch, or **Esc** to close. A search field appears for more than six locations.

The toolbar keeps **Target**, **Assembly**, **C# file**, **Method** and **Source map** together. **Method** expands to fit the remaining space. As the window narrows, **Source map** collapses to an icon, then the selectors wrap to two rows.

Drag a divider to resize the panes. Double-click it to reset the split. Use the expand button in a pane header to give that pane the whole code area. Press **Esc** or click the button again to restore the other panes. In narrow windows the panes stack vertically. Wrapped code keeps its original line number or instruction address.

## Missing build output

If the selected target has no IL2CPP output, the explorer shows the expected location in `Library`. You can still browse C# methods. If only the native library or its symbols are missing, you can also inspect the generated C++.

Build the player in the open project using IL2CPP and the selected architecture, then reselect the method. Unity generates the managed DLLs, PDBs, C++ and native files together. The explorer checks the source against the player PDB.

## Enable C# line highlighting

If Unity's saved IL2CPP command shows that the selected player was built without `EmitSourceMapping`, the explorer displays **C# highlighting unavailable** below the toolbar. Click **Configure…** to open the source map settings, enable the option and rebuild the player. If the option is already enabled, the warning reminds you to rebuild. You can still follow links between C++ and native instructions.

**Source map** shows **Missing** when the build warning is visible. Otherwise, **Available** or **Missing** describes the displayed C++ method, and **Enabled** or **Disabled** describes the project's setting before a method loads. A single method can lack mappings even when the option was enabled. If Unity's build records are missing or conflicting, the explorer skips the build warning.

Open **Source map** to change **Enable EmitSourceMapping**. In narrow windows, use the check or info icon on the right of the toolbar. The checkbox adds or removes `--file-generation-option=EmitSourceMapping` in the open project's additional IL2CPP arguments. Other arguments are preserved. The setting persists in Player Settings and applies to future IL2CPP builds across platforms.

After enabling the option, rebuild the player and reselect the method. Existing builds stay unchanged. If a build script replaces the additional IL2CPP arguments, make sure it keeps the option.

The explorer only changes Player Settings when you change the checkbox. It never starts a build or rewrites generated files.

## How line highlighting works

| Click in | What the explorer selects |
| --- | --- |
| C# | The whole statement, including wrapped lines. Roslyn identifies statement and signature boundaries. Control headers such as `if` and `for` are separate from their bodies. |
| C++ | One generated line, its C# statements and the instructions attributed to that line in the selected native copy. |
| ARM64 or x86-64 | One instruction and all linked C++ lines and C# statements. Ellipses mark gaps between instruction ranges. |

When switching native copies, the explorer carries the matching C++ lines across. When switching generic specializations, it carries the matching C# statements across.

### What the headers mean

| Status | Meaning |
| --- | --- |
| **Unity map** | The generated method contains matching IL2CPP source markers. |
| **No Unity map** | This method has no matching markers. C# clicks leave the other panes unhighlighted. C++ and native instructions can still link through debug information. Check whether `EmitSourceMapping` was enabled when you built the player. |
| **No line data** | The native copy can be disassembled, but usable native line information is unavailable. |
| **No match** | The available mappings contain no link for this selection in that pane. |

**C# to C++** uses only IL2CPP's `//<source_info:...>` comments. Consecutive markers share the following code through the next marker or method end. Comments, blank lines, braces and IL labels are excluded. Unity can emit an expression under a later statement's marker or omit a marker. The earlier statement may highlight only operand loads or have no C++ match.

**C++ to ARM64** uses the selected function's DWARF location in the inline stack. The file and line must match the generated C++ body, even when an IL2CPP helper is the innermost frame. Instructions with line zero or no matching location remain unlinked. Optimized code can share instructions across statements or remove operations entirely.

**C++ to x86-64** uses address ranges recorded in the native PDB for the selected function or inline site. When a zero-length entry and a line covering instructions share an address, the explorer uses the line covering the bytes. An instruction without a matching C++ location stays unlinked.

### Method lookup

- The player PDB identifies the method and validates the source. The explorer resolves the corresponding definition in the linked assembly. For async methods, iterators and coroutines it follows the portable PDB's link to `MoveNext` when available.
- The method list includes expression-bodied properties and individual accessors such as `Thrust.get` and `Thrust.set`.
- For generic overloads and same-named classes, the reader checks IL2CPP's definition index, Unity source markers or a qualified generated signature. Shared definitions can serve several type arguments. If the build lacks enough information to identify the definition, the explorer reports the ambiguity.
- An inline definition can live in the caller's C++ file. Selecting that native copy switches to the corresponding C++ body.

## Windows x86-64 inputs

Install Visual Studio's **Desktop development with C++** workload. The reader uses `vswhere.exe` to locate the x64 DIA runtime (`msdia140.dll`) and MSVC's `dumpbin.exe`. Windows inspection works without an Android NDK. The tool reads the player files without launching the game.

The reader looks under `Library/Bee/artifacts/WinPlayerBuildProgram` in the open Unity project.

| Input | Relative path |
| --- | --- |
| Generated C++ and method tables | `il2cppOutput/cpp` |
| Linked managed assemblies | `ManagedStripped/x64` or `ManagedStripped` |
| Native x86-64 code | `il2cppOutput/build/GameAssembly.dll` |
| Native symbols and line ranges | `il2cppOutput/build/GameAssembly.pdb` |

Keep the DLL and native PDB together from the same build. The reader checks the PE architecture and validates the PDB against the DLL's CodeView GUID and age. The managed DLLs and PDBs in `Library/Bee/PlayerScriptAssemblies` serve a separate purpose. They identify the C# method and its source. Hover over the native header to see the DLL path and PDB identity.

If Windows x86-64 shows no output, confirm that the build used IL2CPP, the target architecture is x64, and Unity retained the files above. The player EXE alone does not contain the inputs.

## ARM64 inputs

The explorer looks for LLVM tools in the Editor's bundled Android NDK, then in `ANDROID_NDK_ROOT` and `ANDROID_NDK_HOME`.

**Unity 2020.3 and 2021.3** ship with incomplete LLVM toolsets. Install NDK r23b or newer alongside the build NDK. Set `ANDROID_NDK_ROOT` to the newer NDK directory containing `toolchains` and restart Unity. Keep the original build NDK selected in Unity's External Tools settings. The explorer uses the newer tools only to inspect completed builds.

Unity produces the two native files during an ARM64 IL2CPP build. Keep them together.

- `libil2cpp.so` supplies the ARM64 instructions.
- `libil2cpp.dbg.so` supplies symbols and DWARF data for inlined copies and C++ line highlighting. With only a symbol table, the explorer can still display standalone disassembly.

Hover over the ARM64 header for the library path, symbol file and ELF build ID. If a file is missing or the IDs differ, the ARM64 pane reports the problem. C# and C++ browsing remain available. The ARM64 gutter shows hexadecimal virtual addresses.

### Where Unity stores build files

All paths below are relative to the open project's `Library` directory. The explorer detects the layout automatically.

| Input | Unity 2020.3 | Unity 2021.3 and later |
| --- | --- | --- |
| Generated C++ | `Il2cppBuildCache/Android/arm64-v8a/il2cppOutput` | `Bee/artifacts/Android/il2cppOutput/cpp` |
| Linked DLLs and PDBs | `PlayerDataCache/Android/Data/Managed` | `Bee/artifacts/Android/ManagedStripped` or its `arm64` subfolder |
| Native files | `Il2cppBuildCache/Android/arm64-v8a/Native/arm64-v8a` | `Bee/artifacts/Android/il2cppOutput/build/arm64-v8a` |

On newer Editors the reader checks player DLLs and PDBs in `Bee/PlayerScriptAssemblies` when available. On Unity 2021.3 it uses the retained linked pair after Unity cleans up the player assemblies.
