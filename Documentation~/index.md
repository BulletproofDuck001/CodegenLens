# How Codegen Lens works

Codegen Lens answers two questions. **Which functions did the build produce for this method?** Then, within a chosen function, **which lines did the compilers associate with this selection?** The first question uses method identities and native symbols. The second uses line information. A function can be available for inspection even when a particular line has no match.

See [method lookup validation](validation.md) for the per-version coverage and timings on Android ARM64 and Windows x86-64.

## Where to find the scripts

All scripts share the `CodegenLens.Editor` assembly. The folders under [Editor](../Editor) group them by responsibility.

| Folder | Contents |
| --- | --- |
| [UI](../Editor/UI) | Editor window, selectors, pane layout, code rendering and selection |
| [Inspection](../Editor/Inspection) | Target selection, method loading and cancellation |
| [Source](../Editor/Source) | Source files, method data, C# parsing and statement boundaries |
| [IL2CPP](../Editor/IL2CPP) | Generated C++ lookup, source markers and mapping settings |
| [Native](../Editor/Native) | Shared native readers, code locations and command-line tools |
| [Native/Android](../Editor/Native/Android) | Android build paths, NDK tools, ELF, DWARF and ARM64 disassembly |
| [Native/Instructions](../Editor/Native/Instructions) | ARM64 and x86-64 operands, instruction explanations and local register uses |
| [Native/Windows](../Editor/Native/Windows) | Windows build paths, PE, DIA, PDB and x86-64 disassembly |

## Inspect a native instruction

[InstructionInspector.cs](../Editor/UI/InstructionInspector.cs) shows details for a direct click in the native pane. Clicking an address or any wrapped part of an instruction selects the same row. Moving the pointer or scrolling leaves the explanation in place. Clicking the selected row again clears it. Choosing a C# or C++ line clears the explanation and highlights its mapped instructions.

The selected target creates a guide for each native method. Both guides use [NativeInstruction.cs](../Editor/Native/Instructions/NativeInstruction.cs) for the operands, summary, detail and display format.

| Target | Instruction syntax | Regression samples |
| --- | --- | --- |
| Android ARM64 | [Arm64Instruction.cs](../Editor/Native/Instructions/Arm64Instruction.cs) reads LLVM syntax, including indexed addresses and register lists. | [188 mnemonics](../Tests/Editor/Arm64Samples.cs) |
| Windows x86-64 | [X64Instruction.cs](../Editor/Native/Instructions/X64Instruction.cs) reads Intel syntax from `dumpbin`, including memory widths, scaled addresses and hexadecimal literals. | [113 mnemonics and prefixed forms](../Tests/Editor/X64Samples.cs) |

[InstructionGuide.cs](../Editor/Native/Instructions/InstructionGuide.cs) looks up to 32 instructions away and shows up to three nearby uses. It stops at control transfers, known branch targets, unsupported instructions and gaps. [Arm64Guide.cs](../Editor/Native/Instructions/Arm64Guide.cs) tracks register aliases and NZCV. [X64Guide.cs](../Editor/Native/Instructions/X64Guide.cs) tracks register aliases and individual condition flags. For example, `inc` changes the zero flag but preserves carry. If a branch needs flags from different instructions, the inspector omits the single **Flags from** link.

The full inspector shows **Inputs** and **Writes** for the selected instruction. A branch can use a preceding comparison to describe its condition. For instance, after `cmp eax,1`, the explanation for `jl` says the jump occurs when `eax` is less than 1 in a signed comparison. **Flags from** jumps back to that comparison. **Value from** links supported stores and ARM64 floating-point comparisons to a preceding register write. **Used by** jumps forward to a reader of a register or flag.

The guide uses static disassembly. It cannot recover live values or tell which path ran. Source highlighting uses the compiler mappings independently of these explanations.

## Follow a click through the code

Suppose you click `return a + b;` in a method from your project.

1. Roslyn identifies the C# statement, including any continuation lines.
2. Codegen Lens looks for Unity’s `source_info` markers for those lines in the selected C++ body.
3. For the selected native location, it highlights instructions whose debug records point to the matching C++ lines. Android ARM64 uses DWARF. Windows x86-64 uses the native PDB.

If no instructions light up, check the pane headers. Unity may have omitted a source marker, or the native compiler may have folded the addition into another operation or attributed it to a different line. The highlighted instruction count alone cannot establish the statement’s execution cost.

## 1. Open the window and choose the input

[package.json](../package.json) declares the Unity version, Mono.Cecil and IMGUI dependencies. [CodegenLens.Editor.asmdef](../Editor/CodegenLens.Editor.asmdef) limits the assembly to the Editor and explicitly references `Mono.Cecil.dll`. The package adds no player component or build callback.

[CodegenLensWindow.cs](../Editor/UI/CodegenLensWindow.cs) supplies **Window → Analysis → Codegen Lens**. `OnEnable` restores the selection from serialized names, creates the inspection and source map controls, and refreshes the assembly list. `OnGUI` draws the selectors, headers, dividers and panes. The window stores the split ratios so resizing survives a reload.

| Selector | What happens when it changes |
| --- | --- |
| Target | Chooses the build reader and refreshes the build check. The project's active target stays unchanged. |
| Assembly | `RefreshAssemblies` asks Unity for player assemblies. `SelectAssembly` takes the assembly's C# paths and sorts them by filename and path. |
| C# file | `SelectFile` resolves the physical file and reads its declarations. When filenames repeat, the menu also shows the folder. |
| Method | `SelectMethod` installs the selected source in the left pane and starts a fresh generated-code lookup. |

[SourceFile.cs](../Editor/Source/SourceFile.cs) uses `CompilationPipeline.GetAssemblies(AssembliesType.Player)`. This means the assembly list and preprocessor symbols reflect the active player target. A project-relative path identifies the file in debug documents. The physical path lets the reader open the file, including files resolved through Unity Package Manager.

## 2. Turn C# text into selectable methods

[CSharpMethodReader.cs](../Editor/Source/CSharpMethodReader.cs) finds a matching pair of Roslyn assemblies shipped with the Editor. It resolves the parser through reflection and uses the assembly's preprocessor symbols when parsing. Newer Editors load Roslyn through `CurrentAssemblies.LoadFromPath`. Older Editors use `Assembly.LoadFrom`.

- `MethodNames` separates the label the user sees from the managed identifier used for lookup. For example, a property getter appears as `Value.get` and is looked up as `get_Value`. It also handles constructors, operators, local functions, indexers and other supported declarations.
- `ReadMethods` keeps the original text, indentation, starting line and first column. The column helps distinguish methods sharing a source line.
- `RecordStatement` records a line interval for a multiline statement or signature. For control flow such as `if` and `for`, the interval covers the header. Clicking the condition does not select the whole block. A line without a recorded interval selects itself.

[SourceMethodReader.cs](../Editor/Source/SourceMethodReader.cs) provides a common `Read` operation for C# and C++. It checks cancellation and adds line and column information to otherwise duplicate labels.

[SourceMethod.cs](../Editor/Source/SourceMethod.cs) holds one pane's text, starting position, identifier and optional mapping data. It splits text into lines on demand. Native code uses the same representation with a separate address label for each row.

## 3. Find the generated C++ body

[CodegenTarget.cs](../Editor/Inspection/CodegenTarget.cs) defines the target contract and `BuildLayout`. A target locates the files and assembles the appropriate binary, debug information and disassembly readers. `BuildLayout.FromBee` handles the shared Unity Bee directory structure, including architecture-specific stripped folders. Codegen Lens reads the open project's `Library`. It does not launch IL2CPP or unpack a player.

[Il2CppMethodReader.cs](../Editor/IL2CPP/Il2CppMethodReader.cs) opens the build artifacts. [ManagedMethodResolver.cs](../Editor/IL2CPP/ManagedMethodResolver.cs) identifies the managed method and its slot in the assembly's IL2CPP method table.

1. `FindPlayerMethod` checks the name and looks for a PDB sequence point inside the selected file, line and column range. It handles compiler-generated state machines, checks the source checksum and rejects ambiguous matches.
2. `FindStrippedMethod` matches the declaring type, full signature and number of generic parameters in the stripped DLL. Stripping can remove methods and change row numbers. Builds that supply symbols and definitions in a single DLL reuse the original method.
3. `MethodSlot` reads Mono.Cecil's `MetadataToken.RID` from the stripped method. A MethodDef row starts at 1 and the table starts at 0, so row 22 maps to slot 21. `CreateMethodResolver` supplies [ElfCppResolver](../Editor/Native/Android/ElfCppResolver.cs) on Android or [PeCppResolver](../Editor/Native/Windows/PeCppResolver.cs) on Windows. Both use [RegisteredMethods](../Editor/IL2CPP/RegisteredMethods.cs) to read the module's native slot for an ordinary method, or follow generic registrations for a generic method or a member of a generic type.
4. If native registration is unavailable, unsupported or yields no C++ body, `ReadGeneratedTables` opens `<assembly>_CodeGen.c`. `ReadPointer` reads the ordinary slot in `s_methodPointers`. `ReadGenericMethods` checks declarations against definition indexes, source markers or a qualified generated signature. This fallback may find fewer bodies. The C++ header tooltip reports the lookup used.
5. `FindBodies` extracts each definition and its original C++ line numbers. `RelatedBodies` pairs a function with its `_inline` definition. `NativeSymbols` supplies both platform readers with the distinct symbols to query. `ReadInlineBody` can retrieve a definition from a caller's generated file.

The managed PDB identifies the method and document. [UnitySourceMap.cs](../Editor/IL2CPP/UnitySourceMap.cs) supplies the C# to C++ line associations. `Apply` collects consecutive `//<source_info:path:line>` markers for the selected file and method, then associates them with following code until another group starts. Blank lines, comments, braces, preprocessor lines and IL labels do not receive links. Missing markers leave the C# link unavailable.

### Reading IL2CPP metadata

[Il2CppMetadata.cs](../Editor/IL2CPP/Il2CppMetadata.cs) reads `global-metadata.dat` through a read-only memory map. It selects a layout from the file header. The same metadata version can appear alongside different native registration sizes. Both targets use this file for generic definitions. Windows also uses it when multiple ordinary functions share an address. On Bee builds the reader can try generated tables when metadata is missing.

| Unity patch tested | Metadata version | Code registration bytes | Metadata registration bytes |
| --- | ---: | ---: | ---: |
| 2020.3.49f1 | 27 | 120 | 128 |
| 2021.3.45f2 | 31 | 120 | 128 |
| 2022.3.62f3 | 31 | 136 | 128 |
| 2023.2.22f1 | 29 | 136 | 128 |
| 6000.0.85f2 | 31 | 136 | 128 |
| 6000.3.27f2 | 39 | 136 | 128 |
| 6000.7.0f1 | 112 | 136 | 112 |

`BuildLayout.Metadata` gives the expected Bee path relative to the target's `il2cppOutput` directory.

| Target | Metadata file |
| --- | --- |
| Android ARM64 | `build/arm64-v8a/Data/Metadata/global-metadata.dat` |
| Windows x86-64 | `data/Metadata/global-metadata.dat` |

`FindDefinition` matches the stripped DLL name to an image in the metadata file. Version 112 records the first method in each image. In earlier formats [Il2CppMetadata.Legacy.cs](../Editor/IL2CPP/Il2CppMetadata.Legacy.cs) uses the type range of each image to locate its first method. The type definitions can be reordered, so the reader checks their stored metadata tokens. Add the method's zero-based slot to that starting index to obtain its global definition index. The reader checks the image bounds, declaring type row, namespace, type name and method name against the stripped DLL. Use metadata from the same build because the starting indexes can change between builds.

Unity 2020.3 keeps the player DLL in `PlayerDataCache`. Its method rows can differ from the linked rows. `LinkedSlot` looks up the namespace, nesting and declaring type in version 27 metadata, then checks each matching method name, parameter count and generic status. For overloads with the same shape, it uses declaration order only when the group counts agree. Missing metadata or a changed group count stops this lookup. The reader checks `Data/Metadata/global-metadata.dat` under `il2cppOutput` and then under the native directory.

In versions 27, 29, 31 and 39, [NativeGenericTable.cs](../Editor/IL2CPP/NativeGenericTable.cs) reads two tables in the native binary. A 16-byte function record selects a specification, pointer slot, invoker and adjustor thunk. The corresponding 12-byte specification identifies the global definition and its type and method arguments. Each table and index is checked before use.

In version 112, `ReadRegistrations` streams [GenericRegistration](../Editor/IL2CPP/GenericRegistration.cs) records. Unity encodes indexes in one, two or four bytes. The caller supplies three counts from the same build to determine the widths of indexes into the native tables.

| Argument | Native field |
| --- | --- |
| `instanceCount` | `Il2CppMetadataRegistration.genericInstsCount` |
| `pointerCount` | `Il2CppCodeRegistration.genericMethodPointersCount` |
| `invokerCount` | `Il2CppCodeRegistration.invokerPointersCount` |

A specification identifies a method definition and the argument lists for its declaring type, the method itself or both. A registration connects that specification to a generic method pointer **slot**. Several specifications can share one slot. Both readers validate the specification, argument, invoker and adjustor thunk indexes as they read the tables. Each registration retains only the method definition index and pointer slot. On both targets, [GenericMethodResolver](../Editor/IL2CPP/GenericMethodResolver.cs) reads the matching native pointer table to get the address.

## 4. Read the native code

[NativeReaders.cs](../Editor/Native/NativeReaders.cs) defines three responsibilities. `IBinaryReader` checks the binary and reports available symbols. `IDebugInfoReader` finds locations and maps addresses to C++ lines. `IDisassembler` decodes a range of bytes into address and instruction pairs.

[NativeMethodReader.cs](../Editor/Native/NativeMethodReader.cs) coordinates those readers. After checking the binary, it rejects invalid ranges and orders standalone copies first. When the Android build has both a symbol table and DWARF, the editor runs `FindStandalone` and `FindDebugCopies` in parallel. `Combine` reuses the displayed copy when its C++ body and ranges match, so the selected instruction stays highlighted. If DWARF splits the same function into multiple ranges, those ranges take precedence. `Read` disassembles only the chosen location and asks for line information when available. A gap between disjoint ranges gets a nonselectable `…` row.

[NativeCopy.cs](../Editor/Native/NativeCopy.cs) represents one standalone function or inline site. It keeps the original caller symbol for overload lookup and derives readable names for the caller and intermediate functions. It merges overlapping and adjacent ranges before counting bytes. ARM64 instructions occupy four bytes each. x86-64 instructions have variable lengths, so unopened Windows locations show bytes. A successful read caches the method and records the decoded instruction count, excluding gap rows.

[ToolProcess.cs](../Editor/Native/ToolProcess.cs) runs command-line tools without a shell or visible window, streams output, drains errors and stops a running child process on cancellation or timeout. A lock around `Process.Start` prevents simultaneous launches on Windows Mono from keeping each other’s output pipes open. Once started, the tools run in parallel.

### Android ARM64

| File | Responsibility |
| --- | --- |
| [AndroidArm64Target.cs](../Editor/Native/Android/AndroidArm64Target.cs) | Locates Bee output under `Android` and falls back to the legacy Android cache when appropriate. Wires up the readers for `libil2cpp.so` and `libil2cpp.dbg.so`. |
| [NdkTools.cs](../Editor/Native/Android/NdkTools.cs) | Implements `ILlvmTools`. Checks the bundled NDK when Android Build Support is installed, then `ANDROID_NDK_ROOT` and `ANDROID_NDK_HOME`. Uses the first complete set of LLVM tools. |
| [ElfBinaryReader.cs](../Editor/Native/Android/ElfBinaryReader.cs) | Uses `llvm-readelf` to check ELF64, AArch64, matching build IDs and available debug sections. Reuses registered function addresses and sizes when the build ID still matches. Falls back to `llvm-nm` for bodies found through the generated tables. |
| [DwarfDebugInfoReader.cs](../Editor/Native/Android/DwarfDebugInfoReader.cs) | Reads functions, inline parents and address intervals with `llvm-dwarfdump`. Uses `llvm-addr2line` in batches and accepts lines from the selected function's frame, C++ file and body range. |
| [Arm64Disassembler.cs](../Editor/Native/Android/Arm64Disassembler.cs) | Uses `llvm-objdump` on the player library. Checks four-byte alignment and verifies that decoding reaches the end of each requested range. |

#### Reading an Android ELF image directly

The Android reader opens a matching ELF pair for the selected C# method, then closes the files after reading the C++ bodies. It retains the matching names, addresses, sizes and build ID for that selection. When the user switches C++ bodies, `MethodInspection.SelectBody` passes the same reader to the native lookup. A different build ID requires a fresh selection.

1. [ElfImage.cs](../Editor/Native/Android/ElfImage.cs) opens `libil2cpp.so` and `libil2cpp.dbg.so` and checks their GNU build IDs. Keep the image open while enumerating symbols and dispose it after the lookup.
2. [ElfFile.cs](../Editor/Native/Android/ElfFile.cs) maps each file read-only. Section headers locate the symbol, string and relocation tables. Program headers describe how each loadable segment maps to the file. Within a segment, `file offset = segment file offset + (address − segment virtual address)`. Reads must fit in the bytes stored on disk.
3. `DataSymbolInfo` looks up a data symbol by name using the debug file’s `.symtab` and its linked string table. `Functions` takes a set of virtual addresses and scans `.symtab` once, returning the address, size and name of each matching function, including aliases at a shared address.
4. `ReadPointer` looks up the pointer’s storage address in the library’s `.rela.dyn`. A zero word on disk can have a relocation. For `R_AARCH64_RELATIVE`, the relocation’s addend gives the target virtual address before the runtime load bias. A zero word without a relocation represents a null pointer.

The reader requires sorted leading ARM64 relative relocations. It rejects packed tables, unsupported relocation types at a requested slot and nonzero pointer words without a relocation. [ElfImageTests.cs](../Tests/Editor/ElfImageTests.cs) constructs small ELF fixtures that exercise these cases without a player build.

#### Finding an ordinary method by its stripped row

[OrdinaryMethodResolver.cs](../Editor/IL2CPP/OrdinaryMethodResolver.cs) uses [IRegistrationImage](../Editor/IL2CPP/IRegistrationImage.cs) to read either an Android ELF image or a Windows PE image. Reading an ordinary pointer requires only the native image, its symbols and the stripped module.

```csharp
using var image = new ElfImage(build.Library, build.Symbols, cancellation);
var resolver = new OrdinaryMethodResolver(image, strippedModule);
ulong? address = resolver.Resolve(strippedMethod);
```

1. The constructor uses [Il2CppCodeRegistration.cs](../Editor/IL2CPP/Il2CppCodeRegistration.cs) to locate `g_CodeRegistration` in the debug symbols. It checks the native symbol size against the two supported 64-bit layouts. In the Editor’s `libil2cpp/il2cpp-class-internals.h`, the last two fields of `Il2CppCodeRegistration` give the module count and the module array pointer. Their offsets are 104 and 112 in the 120-byte layout, or 120 and 128 in the 136-byte layout.
2. `FindModule` compares each `Il2CppCodeGenModule.moduleName` with the stripped module's exact name, including `.dll`. The matching module holds its method count at byte 8 and its pointer table at byte 16. Each count occupies four bytes followed by four bytes of padding.
3. `Resolve` gets the zero-based slot from `ManagedMethodResolver.MethodSlot`. [Il2CppPointerTable.Read](../Editor/IL2CPP/Il2CppPointerTable.cs) checks the bounds and reads the pointer at `table start + slot × 8`. A null result means the slot contains no standalone function. A nonzero target must fall within executable bytes. ARM64 also requires four-byte alignment.
4. Reuse the resolver for other ordinary methods in the same stripped module. Generic methods and members of generic types need separate registration data. The resolver rejects them explicitly.

#### Finding generic method bodies

A generic definition can have several compiled bodies. Its ordinary method slot can be null even when those bodies exist. [GenericMethodResolver.cs](../Editor/IL2CPP/GenericMethodResolver.cs) handles generic methods and members of generic types in Android ARM64 and Windows x86-64 builds.

```csharp
using var image = new ElfImage(build.Library, build.Symbols, cancellation);
using var metadata = new Il2CppMetadata(build.Metadata);
var resolver = new GenericMethodResolver(image, metadata);
var matches = resolver.Resolve(strippedMethod, cancellation).ToArray();
```

1. The constructor reads the generic pointer count at byte 16, the table address at byte 24 and the invoker count at byte 40 of `g_CodeRegistration`. It checks the size of `g_MetadataRegistration` and reads the generic instance count at byte 16. Earlier layouts also have a function table count at byte 32 and a specification count at byte 64. Each table pointer follows its count by eight bytes.
2. `Resolve` obtains the global definition index from the stripped method. It scans the registrations from metadata or the native library and keeps every entry for that definition.
3. Each matching `registration.Slot` selects a pointer at `table start + slot × 8`. `ReadFunction` applies the same pointer and executable address checks as the ordinary resolver. The address points to the method body.

An empty result means there are no registrations for that definition. A registration with a null `address` has no function in its slot. The resolver returns an entry for each matching specification. The picker groups registrations by slot, so different slots at the same address remain distinct. Android resolves these addresses in one ELF symbol scan. Windows checks each generated name against the address in its slot.

#### Finding generated C++ by native address

[MethodInspection.Load](../Editor/Inspection/MethodInspection.cs) creates the reader on the Editor thread so the Android target can locate its playback engine safely. `EditorLookup` runs `Read` in the background. The reader resolves the stripped definition and passes it to [ElfCppResolver.Resolve](../Editor/Native/Android/ElfCppResolver.cs).

```csharp
var reader = new Il2CppMethodReader(file, project, sourceMethod, CodegenTarget.Android);
var bodies = reader.Read(cancellation);
```

1. Look up the distinct nonzero addresses in one `ElfImage.Functions` scan. Keep every symbol at a shared address. The original registrations remain available to the caller.
2. Ask the NDK's `llvm-addr2line` for the C++ filenames at those addresses, including inline frames. A line can point to a brace or an instruction inside a method, so it only helps choose which files to open first.
3. [ReadBySymbols](../Editor/IL2CPP/Il2CppMethodReader.cs) searches the build's generated `.cpp` files for each exact function name and its optional `_inline` body. It skips declarations and rejects conflicting method definition indexes when the caller supplies an index. If the file hints are absent or incomplete, it searches the assembly files, generic files and then the other generated files until all primary symbols are found. This fallback can read much more data.
4. Each result keeps its symbol, filename, signature line and full body. `UnitySourceMap.Apply` supplies the C# links where Unity emitted matching markers. Other inline bodies can still be read from the caller's file using `ReadInlineBody`.

The lookup needs the ELF symbol table and generated C++ files. Missing DWARF lines or unavailable NDK tools only affect the file search. A null pointer or an address without a matching function symbol supplies no C++ candidate.

### Windows x86-64

| File | Responsibility |
| --- | --- |
| [WindowsX64Target.cs](../Editor/Native/Windows/WindowsX64Target.cs) | Locates `WinPlayerBuildProgram` output or the Unity 2020.3 Windows x64 cache. `VisualCppTools` uses `vswhere` to find the MSVC disassembler and the Visual Studio Debug Interface Access (DIA) runtime. |
| [PeFile.cs](../Editor/Native/Windows/PeFile.cs) | Maps `GameAssembly.dll` read-only, checks the x86-64 PE headers and reads the sections, image base and CodeView identity. |
| [PeImage.cs](../Editor/Native/Windows/PeImage.cs) | Looks up registration data in the PDB, reads pointers from the DLL and verifies function names, addresses and sizes. |
| [PeCppResolver.cs](../Editor/Native/Windows/PeCppResolver.cs) | Matches pointer table names to registered addresses, then uses PDB filenames to locate generated C++ definitions. |
| [PeBinaryReader.cs](../Editor/Native/Windows/PeBinaryReader.cs) | Rechecks the image base, PDB GUID and age before using registered addresses for disassembly. |
| [DiaSession.cs](../Editor/Native/Windows/DiaSession.cs) | Loads the DIA library, opens the matching native PDB and enumerates symbols, inline sites and lines. `Handle` wraps a COM pointer. Its numeric slots select methods on the corresponding DIA interface. Disposal releases handles and the library. |
| [PdbDebugInfoReader.cs](../Editor/Native/Windows/PdbDebugInfoReader.cs) | Converts relative addresses using the image base, reconstructs caller chains and excludes recognized trailing static data. A line covers an instruction when its address falls in a positive-length interval for the selected C++ file and body. |
| [X64Disassembler.cs](../Editor/Native/Windows/X64Disassembler.cs) | Uses `dumpbin` on the DLL. Reads variable-length instructions, including continuation lines, and checks that consecutive addresses agree with the decoded byte lengths. |

The Windows **native PDB** connects machine instructions to C++. The **managed PDB** used earlier belongs to a managed assembly. It identifies the C# method and source document.

#### From Windows registration to the C++ picker

1. `DiaSession` opens `GameAssembly.pdb` with the GUID and age from the DLL. The PDB gives the relative virtual address (RVA) of `g_CodeRegistration` and, for generic methods, `g_MetadataRegistration`. Add the DLL image base to convert an RVA to a virtual address.
2. `PeFile` finds the section containing a virtual address. Its file offset is `section raw offset + (address - image base - section RVA)`. Each 64-bit pointer in the DLL already includes the image base. A null function pointer has no standalone code.
3. `RegisteredMethods` keeps each non-null slot and its address. For example, for ordinary slot 21, `ReadPointerNames` reads entry 21 of `s_methodPointers` in the assembly's `_CodeGen.c` file. For generic slots it reads `g_Il2CppGenericMethodPointers`. It stops after finding the requested names, including any overloads needed for inline lookup.
4. `PeCppResolver.FindByName` asks DIA for each name. `PeImage.FunctionSize` accepts one exact match at the slot's address with a nonzero size inside executable code. The linker can place several names at the same address. Checking both fields keeps those implementations distinct.
5. If a selected name fails the address check, lookup stops. Retrying the unverified name from the same table could display the wrong method. DIA queries for global symbols require a name. If the PDB itself is absent, the separate C++ lookup can still read generated tables.
6. `ReadBySymbols` tracks the names still missing a C++ definition. Windows requires all requested names. An `_inline` copy cannot satisfy the check for the standalone function. To flag shared instructions even when the selected method has only one name, `HasSharedAddress` checks for duplicate pointers in the DLL's registration tables. It stops on the first match.
7. Switching bodies reuses the registered addresses and opens a fresh DIA session for the selected symbol and its inline sites. The PDB may attribute the shared instructions to a single C++ body. Only that body receives those highlights.

## 5. Connect selections in both directions

[MethodPanes.cs](../Editor/UI/MethodPanes.cs) owns the three views and remembers which pane started the selection. `SelectLine` clears a repeated click. Otherwise it highlights the clicked line or statement and follows the links below.

| Clicked pane | First lookup | Second lookup |
| --- | --- | --- |
| C# | C# statement lines → C++ rows | Highlighted C++ lines → native rows |
| C++ | C++ row → C# statements | The same C++ line → native rows |
| Native | Instruction row → C++ lines | Highlighted C++ rows → C# statements |

**Line numbers and row indices use different origins.** A `LineMap` key is a one-based line number in the preceding file. Its values are zero-based rows within the current method. `Origins` reverses those pairs. One key can have multiple values in either direction.

For example, if a C++ method starts on line 100, row 4 of that method is line 104 of the file. Codegen Lens uses **104** as the key when looking up native instructions.

`SetNative` keeps the matching C++ lines when a native selection changes location. `SetCpp` carries matching C# statements into the replacement body. `HeaderStatus` distinguishes a missing source map, missing native line data and a selection with no matching rows. The UI uses `PaneStatusKind` to choose the icon and color independently of the wording.

## 6. Manage background work and display results

[MethodInspection.cs](../Editor/Inspection/MethodInspection.cs) owns one window's generated-code state. `Load` clears previous results and requests C++ bodies. `SelectBody` discovers native locations for the chosen body. `SelectLocation` switches the C++ body if an inline site requires it, loads its disassembly and updates the native pane. An old popup cannot select a copy outside the current set.

[EditorLookup.cs](../Editor/Inspection/EditorLookup.cs) tracks one pending read. Starting another read cancels the previous one. Work runs on a background task and the continuation returns to the calling context. A canceled result cannot update the pane. Inline discovery has its own lookup so disassembly and line selection can proceed while the search runs. Changing the method, generated body or target cancels both lookups.

| File | What it draws or controls |
| --- | --- |
| [LensLayout.cs](../Editor/UI/LensLayout.cs) | Computes toolbar fields, warning and header rectangles, pane splits and the stacked layout for narrow windows. |
| [LensGUI.cs](../Editor/UI/LensGUI.cs) | Provides light and dark colors, text fitting, selectors, buttons and icons. |
| [SourceMethodView.cs](../Editor/UI/SourceMethodView.cs) | Stores selected rows, expands tabs, maintains scroll position, draws line numbers or addresses and translates clicks on wrapped lines back to logical lines. |
| [CodeRow.cs](../Editor/UI/CodeRow.cs) | Wraps long lines and colors visible tokens. The original line identity survives wrapping. Token colors have no role in mapping. |
| [CodeLocationPopup.cs](../Editor/UI/CodeLocationPopup.cs) | `CodeLocation` builds titles and details. The popup groups standalone functions and inline callers, handles filtering and keyboard navigation, and returns the chosen `NativeCopy` object. Two rows can have the same title and still select different copies. |

## 7. Understand the Source map control

[SourceMapControl.cs](../Editor/UI/SourceMapControl.cs) distinguishes three questions. Is the project option enabled for a future build? Is the selected build missing Unity’s mapping file? Does this particular method contain usable markers? The first controls **Enabled** or **Disabled**. The second can trigger the rebuild warning. The third controls **Available** or **Missing** after loading a body.

[SourceMappingSettings.cs](../Editor/IL2CPP/SourceMappingSettings.cs) reads and updates only `--file-generation-option=EmitSourceMapping` in Unity's additional IL2CPP arguments. The toggle is disabled during a build. Changing it leaves existing artifacts untouched.

[BuildLayout.MissingSourceMapFile](../Editor/Inspection/CodegenTarget.cs) checks for the target’s stripped assemblies directory and `Il2CppCodeRegistration.cpp` before looking for `Symbols/LineNumberMappings.json` under the generated C++ folder. A missing file tells us what is available now. It cannot establish which flags Unity used. A usable method map takes precedence over this warning. Actual line links come from the `//<source_info:…>` markers in generated C++.

## Where to start debugging

- **A method is missing from the list.** Follow `SelectFile` into `CSharpMethodReader` and check the active assembly's files and defines.
- **C# appears but C++ is missing.** Check `BuildLayout.MissingOutputMessage`, `ManagedMethodResolver`, stripping and the generated method table.
- **C++ appears but C# clicks produce no highlights.** Inspect `UnitySourceMap.Apply` for matching file paths, source lines and markers inside that body.
- **The native pane opens but shows No match.** Check the selected location and the platform reader's `MapLines`. A compiler can remove, combine or reassign instructions. Codegen Lens leaves unmatched rows unlinked.
