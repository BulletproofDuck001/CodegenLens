# How Unity Codegen Explorer works

The explorer answers two questions. **Which functions did the build produce for this method?** Then, within a chosen function, **which lines did the compilers associate with this selection?** The first question uses method identities and native symbols. The second uses line information. A function can be available for inspection even when a particular line has no match.

## Follow a click through the code

Suppose you click `return a + b;` in a method from your project.

1. Roslyn identifies the C# statement, including any continuation lines.
2. The explorer looks for Unity’s `source_info` markers for those lines in the selected C++ body.
3. For the selected native location, it highlights instructions whose debug records point to the matching C++ lines. Android ARM64 uses DWARF. Windows x86-64 uses the native PDB.

If no instructions light up, check the pane headers. Unity may have omitted a source marker, or the native compiler may have folded the addition into another operation or attributed it to a different line. The highlighted instruction count alone cannot establish the statement’s execution cost.

## 1. Open the window and choose the input

[package.json](../package.json) declares the Unity version, Mono.Cecil and IMGUI dependencies. [CodegenExplorer.Editor.asmdef](../Editor/CodegenExplorer.Editor.asmdef) limits the assembly to the Editor and explicitly references `Mono.Cecil.dll`. The package adds no player component or build callback.

[CodegenExplorerWindow.cs](../Editor/CodegenExplorerWindow.cs) supplies **Window → Analysis → Unity Codegen Explorer**. `OnEnable` restores the selection from serialized names, creates the inspection and source map controls, and refreshes the assembly list. `OnGUI` draws the selectors, headers, dividers and panes. The window stores the split ratios so resizing survives a reload.

| Selector | What happens when it changes |
| --- | --- |
| Target | Chooses the build reader and refreshes the build check. The project's active target stays unchanged. |
| Assembly | `RefreshAssemblies` asks Unity for player assemblies. `SelectAssembly` takes the assembly's C# paths and sorts them by filename and path. |
| C# file | `SelectFile` resolves the physical file and reads its declarations. When filenames repeat, the menu also shows the folder. |
| Method | `SelectMethod` installs the selected source in the left pane and starts a fresh generated-code lookup. |

[SourceFile.cs](../Editor/SourceFile.cs) uses `CompilationPipeline.GetAssemblies(AssembliesType.Player)`. This means the assembly list and preprocessor symbols reflect the active player target. A project-relative path identifies the file in debug documents. The physical path lets the reader open the file, including files resolved through Unity Package Manager.

## 2. Turn C# text into selectable methods

[CSharpMethodReader.cs](../Editor/CSharpMethodReader.cs) finds a matching pair of Roslyn assemblies shipped with the Editor. It resolves the parser through reflection and uses the assembly's preprocessor symbols when parsing. Newer Editors load Roslyn through `CurrentAssemblies.LoadFromPath`. Older Editors use `Assembly.LoadFrom`.

- `MethodNames` separates the label the user sees from the managed identifier used for lookup. For example, a property getter appears as `Value.get` and is looked up as `get_Value`. It also handles constructors, operators, local functions, indexers and other supported declarations.
- `ReadMethods` keeps the original text, indentation, starting line and first column. The column helps distinguish methods sharing a source line.
- `RecordStatement` records a line interval for a multiline statement or signature. For control flow such as `if` and `for`, the interval covers the header. Clicking the condition does not select the whole block. A line without a recorded interval selects itself.

[SourceMethodReader.cs](../Editor/SourceMethodReader.cs) provides a common `Read` operation for C# and C++. It checks cancellation and adds line and column information to otherwise duplicate labels.

[SourceMethod.cs](../Editor/SourceMethod.cs) holds one pane's text, starting position, identifier and optional mapping data. It splits text into lines on demand. Native code uses the same representation with a separate address label for each row.

## 3. Find the generated C++ body

[CodegenTarget.cs](../Editor/CodegenTarget.cs) defines the target contract and `BuildLayout`. A target locates the files and assembles the appropriate binary, debug information and disassembly readers. `BuildLayout.FromBee` handles the shared Unity Bee directory structure, including architecture-specific stripped folders. The explorer reads the open project's `Library`. It does not launch IL2CPP or unpack a player.

[Il2CppMethodReader.cs](../Editor/Il2CppMethodReader.cs) resolves the selected declaration in stages.

1. `FindMethod` uses Mono.Cecil to look for managed PDB sequence points in the selected file, line and column range. It also checks the method name and accounts for generated state machines. The reader compares the document checksum with available source and rejects ambiguous matches.
2. `ReadMethods` locates the corresponding definition in the stripped assembly. This matters because a method can exist in the source and still be absent from the player.
3. For an ordinary method, `ReadPointer` uses its position in the stripped module to find the generated symbol in `<assembly>_CodeGen.c`. It also records method symbols for same-name overloads so an inlined caller can show its parameter count.
4. For a generic method, `ReadGenericMethods` searches for emitted specializations and uses available definition indices, source markers or declaration metadata to distinguish definitions. `DefinitionIndex` translates a known pointer-table offset to the generated definition index. The C++ selector lists the bodies that matched.
5. `FindBodies` extracts each definition and its original C++ line numbers. `RelatedBodies` pairs a function with its `_inline` definition. `NativeSymbols` supplies both platform readers with the distinct symbols to query. `ReadInlineBody` can retrieve a definition from a caller's generated file.

The managed PDB identifies the method and document. [UnitySourceMap.cs](../Editor/UnitySourceMap.cs) supplies the C# to C++ line associations. `Apply` collects consecutive `//<source_info:path:line>` markers for the selected file and method, then associates them with following code until another group starts. Blank lines, comments, braces, preprocessor lines and IL labels do not receive links. Missing markers leave the C# link unavailable.

## 4. Read the native code

[NativeReaders.cs](../Editor/NativeReaders.cs) defines three responsibilities. `IBinaryReader` checks the binary and reports available symbols. `IDebugInfoReader` finds locations and maps addresses to C++ lines. `IDisassembler` decodes a range of bytes into address and instruction pairs.

[NativeMethodReader.cs](../Editor/NativeMethodReader.cs) coordinates those readers. `Discover` tries debug records first and can fall back to a symbol table for standalone functions. It rejects invalid ranges and orders standalone copies first. `Read` disassembles only the chosen location and asks for line information when available. A gap between disjoint ranges gets a nonselectable `…` row.

[NativeCopy.cs](../Editor/NativeCopy.cs) represents one standalone function or inline site. It keeps the original caller symbol for overload lookup and derives readable names for the caller and intermediate functions. It merges overlapping and adjacent ranges before counting bytes. ARM64 instructions occupy four bytes each. x86-64 instructions have variable lengths, so unopened Windows locations show bytes. A successful read caches the method and records the decoded instruction count, excluding gap rows.

[ToolProcess.cs](../Editor/ToolProcess.cs) runs command-line tools without a shell or visible window, streams output, drains errors and stops a running child process on cancellation or timeout.

### Android ARM64

| File | Responsibility |
| --- | --- |
| [AndroidArm64Target.cs](../Editor/AndroidArm64Target.cs) | Locates Bee output under `Android` and falls back to the legacy Android cache when appropriate. Wires up the readers for `libil2cpp.so` and `libil2cpp.dbg.so`. |
| [NdkTools.cs](../Editor/NdkTools.cs) | Implements `ILlvmTools`. Tries the Android player's bundled NDK, then `ANDROID_NDK_ROOT` and `ANDROID_NDK_HOME`, and checks that the required host tools exist. |
| [ElfBinaryReader.cs](../Editor/ElfBinaryReader.cs) | Uses `llvm-readelf` to check ELF64, AArch64, matching build IDs and available debug sections. `llvm-nm` supplies standalone symbol ranges when needed. |
| [DwarfDebugInfoReader.cs](../Editor/DwarfDebugInfoReader.cs) | Reads functions, inline parents and address intervals with `llvm-dwarfdump`. Uses `llvm-addr2line` in batches and accepts lines from the selected function's frame, C++ file and body range. |
| [Arm64Disassembler.cs](../Editor/Arm64Disassembler.cs) | Uses `llvm-objdump` on the player library. Checks four-byte alignment and verifies that decoding reaches the end of each requested range. |

### Windows x86-64

| File | Responsibility |
| --- | --- |
| [WindowsX64Target.cs](../Editor/WindowsX64Target.cs) | Locates `WinPlayerBuildProgram` output. `VisualCppTools` uses `vswhere` to find the MSVC disassembler and the Visual Studio Debug Interface Access (DIA) runtime. |
| [PeBinaryReader.cs](../Editor/PeBinaryReader.cs) | Checks that `GameAssembly.dll` is a 64-bit x86 PE image. Reads its image base and the CodeView GUID and age used to verify `GameAssembly.pdb`. |
| [DiaSession.cs](../Editor/DiaSession.cs) | Loads the DIA library, opens the matching native PDB and enumerates symbols, inline sites and lines. `Handle` wraps a COM pointer. Its numeric slots select methods on the corresponding DIA interface. Disposal releases handles and the library. |
| [PdbDebugInfoReader.cs](../Editor/PdbDebugInfoReader.cs) | Converts relative addresses using the image base, reconstructs caller chains and excludes recognized trailing static data. A line covers an instruction when its address falls in a positive-length interval for the selected C++ file and body. |
| [X64Disassembler.cs](../Editor/X64Disassembler.cs) | Uses `dumpbin` on the DLL. Reads variable-length instructions, including continuation lines, and checks that consecutive addresses agree with the decoded byte lengths. |

The Windows **native PDB** connects machine instructions to C++. The **managed PDB** used earlier belongs to a managed assembly. It identifies the C# method and source document.

## 5. Connect selections in both directions

[MethodPanes.cs](../Editor/MethodPanes.cs) owns the three views and remembers which pane started the selection. `SelectLine` clears a repeated click. Otherwise it highlights the clicked line or statement and follows the links below.

| Clicked pane | First lookup | Second lookup |
| --- | --- | --- |
| C# | C# statement lines → C++ rows | Highlighted C++ lines → native rows |
| C++ | C++ row → C# statements | The same C++ line → native rows |
| Native | Instruction row → C++ lines | Highlighted C++ rows → C# statements |

**Line numbers and row indices use different origins.** A `LineMap` key is a one-based line number in the preceding file. Its values are zero-based rows within the current method. `Origins` reverses those pairs. One key can have multiple values in either direction.

For example, if a C++ method starts on line 100, row 4 of that method is line 104 of the file. The explorer uses **104** as the key when looking up native instructions.

`SetNative` keeps the matching C++ lines when a native selection changes location. `SetCpp` carries matching C# statements into the replacement body. `HeaderStatus` distinguishes a missing source map, missing native line data and a selection with no matching rows. The UI uses `PaneStatusKind` to choose the icon and color independently of the wording.

## 6. Manage background work and display results

[MethodInspection.cs](../Editor/MethodInspection.cs) owns one window's generated-code state. `Load` clears previous results and requests C++ bodies. `SelectBody` discovers native locations for the chosen body. `SelectLocation` switches the C++ body if an inline site requires it, loads its disassembly and updates the native pane. An old popup cannot select a copy outside the current set.

[EditorLookup.cs](../Editor/EditorLookup.cs) tracks one pending read. Starting another read cancels the previous one. Work runs on a background task and the continuation returns to the calling context. A canceled result cannot update the pane. The source map check has its own lookup so it can run independently of method selection.

| File | What it draws or controls |
| --- | --- |
| [ExplorerLayout.cs](../Editor/ExplorerLayout.cs) | Computes toolbar fields, warning and header rectangles, pane splits and the stacked layout for narrow windows. |
| [ExplorerGUI.cs](../Editor/ExplorerGUI.cs) | Provides light and dark colors, text fitting, selectors, buttons and icons. |
| [SourceMethodView.cs](../Editor/SourceMethodView.cs) | Stores selected rows, expands tabs, maintains scroll position, draws line numbers or addresses and translates clicks on wrapped lines back to logical lines. |
| [CodeRow.cs](../Editor/CodeRow.cs) | Wraps long lines and colors visible tokens. The original line identity survives wrapping. Token colors have no role in mapping. |
| [CodeLocationPopup.cs](../Editor/CodeLocationPopup.cs) | `CodeLocation` builds titles and details. The popup groups standalone functions and inline callers, handles filtering and keyboard navigation, and returns the chosen `NativeCopy` object. Two rows can have the same title and still select different copies. |

## 7. Understand the Source map control

[SourceMapControl.cs](../Editor/SourceMapControl.cs) distinguishes three questions. Is the project option enabled for a future build? Was the existing player built without it? Does this particular method contain usable markers? The first controls **Enabled** or **Disabled**. The second can trigger the rebuild warning. The third controls **Available** or **Missing** after loading a body.

[SourceMappingSettings.cs](../Editor/SourceMappingSettings.cs) reads and updates only `--file-generation-option=EmitSourceMapping` in Unity's additional IL2CPP arguments. The toggle is disabled during a build. Changing it leaves existing artifacts untouched.

`BuiltWithoutMapping` checks the target's generated output, legacy settings or saved Bee build commands and response files. It checks the generated C++ directory to avoid using another target's command. A mapping file can suppress the warning, but the actual line links come from the C++ markers. Missing or inconclusive build records cannot establish that mapping was disabled.

## Where to start debugging

- **A method is missing from the list.** Follow `SelectFile` into `CSharpMethodReader` and check the active assembly's files and defines.
- **C# appears but C++ is missing.** Check `BuildLayout.MissingOutputMessage`, `FindMethod`, stripping and the generated method table.
- **C++ appears but C# clicks produce no highlights.** Inspect `UnitySourceMap.Apply` for matching file paths, source lines and markers inside that body.
- **The native pane opens but shows No match.** Check the selected location and the platform reader's `MapLines`. A compiler can remove, combine or reassign instructions. The explorer leaves unmatched rows unlinked.
