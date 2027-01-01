# Codegen Lens

Inspect the C# source, generated IL2CPP C++ and native instructions of a method in a completed Android ARM64 or Windows x86-64 build. Click a line in any pane to follow its matches in the other two.

![Codegen Lens highlights the C# cooldown subtraction, five generated C++ lines and four ARM64 instructions.](Documentation~/images/arm64-overview.png)

[Install](#install) · [Compatibility](#compatibility) · [Inspect a method](#inspect-a-method) · [Instruction guide](#explain-arm64-and-x86-64-instructions) · [Code walkthrough](Documentation~/index.md) · [Changelog](CHANGELOG.md)

## Install

Use **Unity 2020.3.49f1 or later** with Git installed. No GitHub account is required.

1. Open Unity's **Package Manager** and select **+ → Install package from git URL**. Older Editors call this **Add package from git URL**. See [Unity's Git installation guide](https://docs.unity3d.com/6000.0/Documentation/Manual/upm-ui-giturl.html) for the menu location.
2. Paste one of the following URLs and select **Install** or **Add**.

   **Pinned release [v0.1.0](https://github.com/BulletproofDuck001/CodegenLens/releases/tag/v0.1.0) (recommended)**

   ```text
   https://github.com/BulletproofDuck001/CodegenLens.git#v0.1.0
   ```

   **Latest commit on `main`**

   ```text
   https://github.com/BulletproofDuck001/CodegenLens.git
   ```

3. Open **Window → Analysis → Codegen Lens**.

Unity resolves Mono.Cecil and IMGUI automatically. Codegen Lens uses the Editor's bundled Roslyn parser. If you already have a local checkout, you can instead choose **Install package from disk** and select its [package.json](package.json).

## Compatibility

On each of the seven **Windows Editor** versions below, we installed Codegen Lens in a clean project using the pinned v0.1.0 URL in Unity Package Manager. All 163 Edit Mode tests passed on every version (1,141 test runs in total).

We also tested IL2CPP build discovery, method lookup and line selection headlessly on both targets. See the [per-version validation results](Documentation~/validation.md). The macOS and Linux Editors remain untested.

| Unity Editor on Windows | Android ARM64 | Windows x86-64 |
| --- | --- | --- |
| 2020.3.49f1 | Passed with external NDK | Passed |
| 2021.3.45f2 | Passed with external NDK | Passed |
| 2022.3.62f3 | Passed | Passed |
| 2023.2.22f1 | Passed | Passed |
| 6000.0.85f2 | Passed | Passed |
| 6000.3.27f2 | Passed | Passed |
| 6000.7.0f1 | Passed | Passed |

Install the build support module for your target to create a player. To inspect an existing build, check the tools below.

| Target | Requirements for native inspection |
| --- | --- |
| [Android ARM64](#arm64-inputs) | Android NDK with LLVM tools. On Unity 2020.3 and 2021.3, use a separate NDK r23b or newer for inspection. |
| [Windows x86-64](#windows-x86-64-inputs) | Windows Editor and Visual Studio with the x64 C++ tools and DIA SDK. Windows Build Support (IL2CPP) is needed to produce a player. |

The Windows reader supports Unity 2020.3's IL2CPP cache and the Bee layout used by newer Editors. Windows 32-bit, Windows ARM64 and Mono player builds are unsupported.

## Inspect a method

**Codegen Lens reads build artifacts only from the open project's `Library` directory.** You don't need an APK, AAB or Windows player executable.

1. Set the active player target and choose IL2CPP. For Windows, select Intel 64-bit. For Android, enable ARM64.
2. In **Window → Analysis → Codegen Lens**, choose the build to inspect under **Target**. On Windows, the default is Windows x86-64 when the active target is Windows 64-bit and Android ARM64 otherwise. The assembly list and C# declarations still use the active player target's defines.
3. If you already have a mapped build, skip to step 4. Otherwise, open **Source map** in the top bar, check **Enable EmitSourceMapping** and build the player. This generates the [source mappings](#enable-c-line-highlighting) needed for C# highlighting.
4. Choose a player assembly, C# file and method or property accessor. The left pane shows the source with its original line numbers.
5. Click the code, line number or instruction address. Related rows scroll into view. Click the same row again to clear all highlights.

In this Windows build, selecting `thrust[i] = sum` highlights five lines of generated C++ and four x86-64 instructions. The four instructions fall into two separate groups.

![Windows x86-64 view with line 18 selected and two separate groups of native instructions highlighted.](Documentation~/images/x86-64-overview.png)

<details>
<summary>See a multiline call and an object initializer</summary>

Select either line of the call to `ThrusterContainer.Tick`. Codegen Lens selects lines 15–16 together, even though the narrow C# pane wraps the text across four rows.

![Android ARM64 view with a two-line C# call selected, 26 C++ lines and 14 instructions mapped.](Documentation~/images/arm64-multiline-call.png)

The same rule applies to the fields of an object initializer. Selecting one assignment highlights the entire statement, from `new FleetJob` to its closing brace.

![Windows x86-64 view with all nine lines of the FleetJob initializer selected.](Documentation~/images/x86-64-initializer.png)

</details>

### Compare native code locations

The **C++** header lets you choose a generated IL2CPP body or generic specialization. When a method has multiple native copies, click **N locations** in the **ARM64** or **x86-64** header to compare them. In narrow panes the button shows just the layers icon and the count.

On Android ARM64, you can inspect the standalone function while the spinner in the header shows **Finding inlined copies…**. The location count updates when the search finishes. If the compiler only inlined the method, the first available caller opens after the search.

- **Standalone function** shows the method compiled separately. Codegen Lens selects it first when available.
- **Inlined into callers** lists functions that contain the method's instructions. **Via** identifies an intermediate caller when the compiler inlined more than one level.

| Android ARM64 | Windows x86-64 |
| --- | --- |
| ![Four locations for ReactorContainer.TryDraw, including a copy in InlineSoa.Tick via WeaponContainer.Tick.](Documentation~/images/arm64-locations.png) | ![Five locations for TryDraw, with two different paths through InlineSoa.Tick.](Documentation~/images/x86-64-locations.png) |

Each row shows the address and instruction count. On x86-64, a location shows its size in bytes until you open it. Codegen Lens caches each location while you browse the method. If one fails to load, you can still choose another. Use the arrow keys and **Enter** to switch, or **Esc** to close. A search field appears for more than six locations.

<details>
<summary>Compare the standalone and inlined copies of the same method</summary>

In the standalone ARM64 function, `energy -= amount` maps to a subtraction and a store.

![Standalone ARM64 copy of TryDraw with fsub and str highlighted for line 17.](Documentation~/images/arm64-standalone.png)

Switch to **InlineSoa.Tick** via **WeaponContainer.Tick**. The source selection stays on line 17. This copy uses `fadd` and `str`, with a gap between their addresses.

![Inlined ARM64 copy with an ellipsis between the highlighted instructions.](Documentation~/images/arm64-inlined.png)

On Windows, the copy in **InlineSoa.Tick** via **ThrusterContainer.Tick** maps the same line to a load, subtraction and store.

![Inlined x86-64 copy showing movss, subss and movss for the same C# statement.](Documentation~/images/x86-64-inlined.png)

</details>

### Resize the panes

The toolbar keeps **Target**, **Assembly**, **C# file**, **Method** and **Source map** together. **Method** expands to fit the remaining space. As the window narrows, **Source map** collapses to an icon, then the selectors wrap to two rows.

Drag a divider to resize the panes. Double-click it to reset the split. Use the expand button in a pane header to give that pane the whole code area. Press **Esc** or click the button again to restore the other panes. In narrow windows the panes stack vertically. Wrapped code keeps its original line number or instruction address.

<details>
<summary>See the expanded C++ pane and the stacked layout</summary>

![Expanded C++ pane showing the source marker and five generated lines for the selected C# statement.](Documentation~/images/expanded-cpp.png)

![Narrow Codegen Lens window with the selectors on two rows and the three linked panes stacked vertically.](Documentation~/images/stacked-panes.png)

</details>

## Explain ARM64 and x86-64 instructions

Click an instruction or its address to see what it does with its operands and highlight the related C# and C++ lines. Click another instruction to change the explanation, or click the same row again to clear it. Selecting source code only highlights the mapped instructions.

On **Windows x86-64**, `subss xmm0,xmm1` subtracts the low float in `xmm1` from the low float in `xmm0` and writes the result back to `xmm0`.

![The x86-64 instruction inspector shows that subss reads xmm0 and xmm1, writes to xmm0 and feeds a movss instruction.](Documentation~/images/x86-64-inspector.png)

On **Android ARM64**, `fsub s0, s1, s0` subtracts the old value of `s0` from `s1` and writes the result to `s0`. Both the comparison and the store use that result.

![The ARM64 inspector shows the inputs and result of fsub, with links to fcmp and str.](Documentation~/images/arm64-inspector.png)

**Inputs** lists the registers, constants, memory operands or flags the instruction uses. **Writes** shows what it changes. For a conditional jump, the inspector can use an earlier comparison to explain the condition in terms of its operands.

Click **Used by** to jump to a nearby instruction that reads the result. **Flags from** points to the instruction that set the condition flags. **Value from** points to a nearby instruction that supplied a register value. These links use the disassembly. Codegen Lens cannot see live register values or tell which branch ran.

<details>
<summary>Follow a comparison, a branch and a memory write on both targets</summary>

Start with the comparison. Follow **Used by** to the conditional jump, then use **Flags from** to return to the comparison. On the store, **Value from** takes you to the subtraction that produced the value being saved.

| Android ARM64 | Windows x86-64 |
| --- | --- |
| **Compare** · `fcmp` sets NZCV | **Compare** · `comiss` sets flags |
| ![fcmp compares s0 with zero and links to b.le.](Documentation~/images/arm64-compare.png) | ![comiss compares the low floats in xmm2 and xmm1 and links to ja.](Documentation~/images/x86-64-compare.png) |
| **Branch** · `b.le` reads NZCV | **Branch** · `ja` jumps if above |
| ![The ARM64 branch explanation links back to fcmp and describes the unordered case.](Documentation~/images/arm64-branch.png) | ![The x86-64 branch explanation names the compared registers and links back to comiss.](Documentation~/images/x86-64-branch.png) |
| **Store** · `str` writes four bytes | **Store** · `movss` writes the low float |
| ![str stores s0 at the address in x2 and links to fsub.](Documentation~/images/arm64-store.png) | ![movss stores the low 32 bits of xmm0 at the address in r9 and links to subss.](Documentation~/images/x86-64-store.png) |

</details>

<details>
<summary>Compare how the same C# multiplication compiles on ARM64 and x86-64</summary>

Selecting either instruction leads back to `float target = throttle * maxThrust` on line 10. The **Used by** links show where each build uses the result next.

![ARM64 fmul multiplies s10 by s9, writes s9 and links to another fmul.](Documentation~/images/arm64-multiply.png)

![Windows mulss multiplies the low floats in xmm6 and xmm8, writes xmm6 and links to movaps.](Documentation~/images/x86-64-multiply.png)

</details>

<details>
<summary>Read a bit-field shift and a loop increment</summary>

![The ARM64 sbfiz explanation identifies the low 32 bits of x21, the shift by two and the sign extension into x22.](Documentation~/images/arm64-shift.png)

![The x86-64 inc explanation shows that r12d increases by one and the carry flag stays unchanged.](Documentation~/images/x86-64-increment.png)

</details>

Maximize the native pane to see the full inspector in a small window. The chevron collapses its details. Explanations work without source maps. If the inspector doesn't recognize an instruction, the original disassembly and any mapped lines remain available.

## Missing build output

If the selected target has no IL2CPP output, Codegen Lens shows the expected location in `Library`. You can still browse C# methods. If only the native library or its symbols are missing, you can also inspect the generated C++.

Build the player in the open project using IL2CPP and the selected architecture, then reselect the method. Unity generates the managed DLLs, PDBs, C++ and native files together. Codegen Lens checks the source against the player PDB.

<details>
<summary>See where Codegen Lens expects the Android build</summary>

![C# remains visible while the C++ pane shows the expected Android IL2CPP folder under Library.](Documentation~/images/missing-build.png)

</details>

## Enable C# line highlighting

Codegen Lens checks the selected target’s generated C++ folder for `Symbols/LineNumberMappings.json`. If the build output is present but this file is missing, it displays **C# highlighting unavailable** below the toolbar. The warning clears if the selected method has usable source markers. Click **Configure…** to open the source map settings, enable the option and rebuild the player. If the option is already enabled, the warning reminds you to rebuild. You can still follow links between C++ and native instructions.

![Android ARM64 toolbar with the C# highlighting unavailable warning and Configure action.](Documentation~/images/missing-source-map.png)

**Source map** shows **Missing** when the build warning is visible. Otherwise, **Available** or **Missing** describes the displayed C++ method, and **Enabled** or **Disabled** describes the project's setting before a method loads. A single method can lack mappings even when the option was enabled. Moving the project with its build output does not affect this check.

Open **Source map** to change **Enable EmitSourceMapping**. In narrow windows, use the check or info icon on the right of the toolbar. The checkbox adds or removes `--file-generation-option=EmitSourceMapping` in the open project's additional IL2CPP arguments. Other arguments are preserved. The setting persists in Player Settings and applies to future IL2CPP builds across platforms.

![Unity source mapping popup with Enable EmitSourceMapping checked.](Documentation~/images/source-map-setting.png)

After enabling the option, rebuild the player and reselect the method. Existing builds stay unchanged. If a build script replaces the additional IL2CPP arguments, make sure it keeps the option.

Codegen Lens only changes Player Settings when you change the checkbox. It never starts a build or rewrites generated files.

## How line highlighting works

| Click in | What Codegen Lens selects |
| --- | --- |
| C# | The whole statement, including wrapped lines. Roslyn identifies statement and signature boundaries. Control headers such as `if` and `for` are separate from their bodies. |
| C++ | One generated line, its C# statements and the instructions attributed to that line in the selected native copy. |
| ARM64 or x86-64 | One instruction and all linked C++ lines and C# statements. Ellipses mark gaps between instruction ranges. |

When switching native copies, Codegen Lens carries the matching C++ lines across. When switching generic specializations, it carries the matching C# statements across.

<details>
<summary>Trace the cooldown subtraction back to C# from either pane</summary>

Selecting generated C++ line 2002 highlights C# line 8 and three ARM64 instructions.

![C++ line 2002 selected with fsub, fcmp and str highlighted in the ARM64 pane.](Documentation~/images/cpp-selection.png)

Selecting `fsub` narrows the view to one instruction. The linked C++ and C# lines stay highlighted while the inspector explains the operands.

![ARM64 fsub selected with its register details and one matching line in each source pane.](Documentation~/images/arm64-selection.png)

</details>

### What the headers mean

| Status | Meaning |
| --- | --- |
| **Unity map** | The generated method contains matching IL2CPP source markers. |
| **No Unity map** | This method has no matching markers. C# clicks leave the other panes unhighlighted. C++ and native instructions can still link through debug information. Check whether `EmitSourceMapping` was enabled when you built the player. |
| **No line data** | The native copy can be disassembled, but usable native line information is unavailable. |
| **No match** | The available mappings contain no link for this selection in that pane. |

<details>
<summary>Why can the C++ pane show five matches while the native pane shows none?</summary>

In this Windows build, Unity links C# line 8 to five C++ lines. The native PDB has no matching instruction range for those lines in the standalone copy. The instructions are still visible, and you can select them for an explanation.

![The C++ header reports five mapped lines while the x86-64 header shows No match.](Documentation~/images/x86-64-no-match.png)

</details>

**C# to C++** uses only IL2CPP's `//<source_info:...>` comments. Consecutive markers share the following code through the next marker or method end. Comments, blank lines, braces and IL labels are excluded. Unity can emit an expression under a later statement's marker or omit a marker. The earlier statement may highlight only operand loads or have no C++ match.

Codegen Lens displays project-relative paths in source markers, file tooltips and build messages. For external source files without a recognizable Unity folder, it shows only the filename. Mapping uses the original paths in the build.

**C++ to ARM64** uses the selected function's DWARF location in the inline stack. The file and line must match the generated C++ body, even when an IL2CPP helper is the innermost frame. Instructions with line zero or no matching location remain unlinked. Optimized code can share instructions across statements or remove operations entirely.

**C++ to x86-64** uses address ranges recorded in the native PDB for the selected function or inline site. When a zero-length entry and a line covering instructions share an address, Codegen Lens uses the line covering the bytes. An instruction without a matching C++ location stays unlinked.

### Method lookup

- The player PDB identifies the method and validates the source. Codegen Lens resolves the corresponding definition in the linked assembly. For async methods, iterators and coroutines it follows the portable PDB's link to `MoveNext` when available.
- The method list includes expression-bodied properties and individual accessors such as `Thrust.get` and `Thrust.set`.
- On Android ARM64 and Windows x86-64, Codegen Lens first tries the native IL2CPP registration tables. On the tested Unity 2020.3 through 6.7 builds, this also finds methods on generic types and fully shared bodies that have no declaration in the selected assembly's generated file. Pick a specialization from the **C++** header. Names come from the IL2CPP symbols, so `Single` means C# `float` and `Int32` means `int`.
- Bee builds without usable registration data can use the generated C++ tables. This lookup can miss specializations. Hover over the **C++** header to see how Codegen Lens found the body and why it fell back, if applicable.
- Unity 2020.3 requires `global-metadata.dat` to recover linked method slots from the cached player assemblies. Keep `Data/Metadata` in the cached IL2CPP output or native folder. If linking removes one of several indistinguishable overloads, the reader reports the ambiguity.
- An inline definition can live in the caller's C++ file. Selecting that native copy switches to the corresponding C++ body.

## Windows x86-64 inputs

Install Visual Studio's **Desktop development with C++** workload. The reader uses `vswhere.exe` to locate the x64 DIA runtime (`msdia140.dll`) and MSVC's `dumpbin.exe`. Windows inspection works without an Android NDK. The tool reads the player files without launching the game.

Codegen Lens checks the open project's `Library` folder. It uses the Bee build when its generated C++ folder exists. Otherwise it checks the Unity 2020.3 cache. All files come from the selected layout.

| Input | Unity 2020.3 | Unity 2021.3 and later |
| --- | --- | --- |
| Generated C++ and method tables | `Il2cppBuildCache/Windows/x64/il2cppOutput` | `Bee/artifacts/WinPlayerBuildProgram/il2cppOutput/cpp` |
| Managed assemblies | `PlayerDataCache/Win64/Data/Managed` | `Bee/artifacts/WinPlayerBuildProgram/ManagedStripped/x64` or its parent |
| `GameAssembly.dll` and `GameAssembly.pdb` | `Il2cppBuildCache/Windows/x64/Native` | `Bee/artifacts/WinPlayerBuildProgram/il2cppOutput/build` |

On Bee builds, the Windows reader also uses `Bee/artifacts/WinPlayerBuildProgram/il2cppOutput/data/Metadata/global-metadata.dat` for generic methods and to distinguish ordinary methods that share machine code. If this lookup is unavailable, Codegen Lens tries the generated tables.

Codegen Lens reads the generated function name and the address in `GameAssembly.dll` from the same IL2CPP slot. The PDB must identify that name at the registered address. If verification fails, Codegen Lens reports the slot and address. Check that the generated C++, `GameAssembly.dll` and `GameAssembly.pdb` come from the same build. If the PDB is missing entirely, the generated tables can still provide C++.

The Windows linker can merge functions that compile to identical machine code. This optimization is called **identical COMDAT folding (ICF)**. When several functions share an address, `dumpbin` may label a `call` with a different function name than the one in the generated C++. Codegen Lens displays that label unchanged.

You can select each matching body in the **C++** header. The native pane may show identical instructions for several choices, while only one has matching PDB lines. Codegen Lens highlights instructions only when the PDB points to the selected C++ body.

Keep the DLL and native PDB together from the same build. The reader checks the PE architecture and validates the PDB against the DLL's CodeView GUID and age. On Bee builds, the reader uses the managed DLLs and PDBs in `Library/Bee/PlayerScriptAssemblies` when available to identify the C# method and its source. Hover over the native header to see the DLL path and PDB identity.

If Windows x86-64 shows no output, confirm that the build used IL2CPP, the target architecture is x64, and Unity retained the files above. The player EXE alone does not contain the inputs.

## ARM64 inputs

You can inspect an existing Android ARM64 build without Android Build Support. Codegen Lens checks the bundled NDK when the module is installed, then tries `ANDROID_NDK_ROOT` and `ANDROID_NDK_HOME` in that order. Set either variable to the NDK folder containing `toolchains` and restart Unity.

If no NDK has all the required LLVM tools, the ARM64 pane shows setup instructions. You can still browse C# and C++ and follow their links when source mapping is available.

**Unity 2020.3 and 2021.3** ship with incomplete LLVM toolsets. Use NDK r23b or newer for inspection. Keep the original build NDK selected in Unity's External Tools settings.

Unity produces the two native files during an ARM64 IL2CPP build. Keep them together.

- `libil2cpp.so` supplies the ARM64 instructions.
- `libil2cpp.dbg.so` supplies symbols and DWARF data for inlined copies and C++ line highlighting. With only a symbol table, Codegen Lens can still display standalone disassembly.

Hover over the ARM64 header for the library path, symbol file and ELF build ID. If a file is missing or the IDs differ, the ARM64 pane reports the problem. C# and C++ browsing remain available. The ARM64 gutter shows hexadecimal virtual addresses.

### Where Unity stores build files

All paths below are relative to the open project's `Library` directory. Codegen Lens detects the layout automatically.

| Input | Unity 2020.3 | Unity 2021.3 and later |
| --- | --- | --- |
| Generated C++ | `Il2cppBuildCache/Android/arm64-v8a/il2cppOutput` | `Bee/artifacts/Android/il2cppOutput/cpp` |
| Linked DLLs and PDBs | `PlayerDataCache/Android/Data/Managed` | `Bee/artifacts/Android/ManagedStripped` or its `arm64` subfolder |
| Native files | `Il2cppBuildCache/Android/arm64-v8a/Native/arm64-v8a` | `Bee/artifacts/Android/il2cppOutput/build/arm64-v8a` |

For generic method lookup on Android Bee builds, the reader also looks for `Bee/artifacts/Android/il2cppOutput/build/arm64-v8a/Data/Metadata/global-metadata.dat`. Unity generates this file during the build. Ordinary methods in Android Bee builds can use native registration without it.

On newer Editors the reader checks player DLLs and PDBs in `Bee/PlayerScriptAssemblies` when available. On Unity 2021.3 it uses the retained linked pair after Unity cleans up the player assemblies.

## License

Codegen Lens is available under the [MIT License](LICENSE.md). Third-party dependencies retain their own licenses.
