# Method lookup validation

The benchmark measures how often Codegen Lens can find **every implementation** of a selected method. Line highlighting has a separate dependency on Unity source markers and the native compiler's debug information.

## Test setup

The same small C# project was built in Release with IL2CPP and `EmitSourceMapping` for Android ARM64 and Windows x86-64 on a Windows host. The tests include overloads, nested types, methods on generic types, generic methods, shared bodies and methods whose managed row changed after linking. The original comparison ran 146 Edit Mode tests in each of the seven Editors. The later Windows verification below ran the expanded suite. The checks ran headlessly.

## From a selectable C# declaration

For each declaration retained in a build, compare the set of generated C++ body names with the expected implementations from the build's pointer tables and native symbols. Count a case only if every expected name is present and there are no extras. Exclude inline copies from this count. Each row covers 39 Android and 38 Windows selections.

| Unity patch | Android generated tables | Android registration | Windows generated tables | Windows registration |
| --- | ---: | ---: | ---: | ---: |
| 2020.3.49f1 | 34 | 39 | 33 | 38 |
| 2021.3.45f2 | 34 | 39 | 33 | 38 |
| 2022.3.62f3 | 32 | 39 | 31 | 38 |
| 2023.2.22f1 | 32 | 39 | 31 | 38 |
| 6000.0.85f2 | 32 | 39 | 31 | 38 |
| 6000.3.27f2 | 32 | 39 | 31 | 38 |
| 6000.7.0f1 | 35 | 39 | 34 | 38 |
| **Total** | **231 / 273** | **273 / 273** | **224 / 266** | **266 / 266** |

Both paths found all 441 ordinary cases. Registration found all 98 generic cases, up from 14 complete results with the generated tables. The native readers also returned disassembly for all 118 sampled body selections across the 14 builds.

## From a known linked definition

The broader check includes Unity and framework assemblies. A definition counts once per build. Most of these definitions have no selectable C# file in the project. The baseline comes from the earlier comparison of the generated-table reader on the same fixture and Unity patches. The fresh builds reproduced the per-build totals. For Unity 2020.3 the bulk check used retained linked assemblies. The source selection check above used only the normal project cache.

| Non-abstract definitions | Count | Generated tables, complete | Registration, complete |
| --- | ---: | ---: | ---: |
| Ordinary | 165,177 | 165,177 | 165,177 |
| Generic, including methods on generic types | 15,288 | 158 | 15,122 |
| **Total** | **180,465** | **165,335 (91.62%)** | **180,299 (99.91%)** |

The independent check compared 285,321 non-null pointer slots against generated C++ and native symbols. All matched. Several slots can name the same implementation. The remaining 166 definitions had no callable target. Of these, 102 had no generic specification, 16 had only open type arguments and 48 had null pointers.

## Windows lookup by name and address

For each patch we built a fresh Windows x86-64 player and ran the 163 package tests plus one integration test in the matching Editor. All passed. The integration test required the name and address lookup to return the exact set of generated function names for 38 declarations per build, including seven generic cases. It also checked the starting address and decoded instructions for a sample of bodies.

| Unity patch | Declarations | C++ bodies | Disassembled samples | Non-null slots checked |
| --- | ---: | ---: | ---: | ---: |
| 2020.3.49f1 | 38 / 38 | 47 | 7 | 18,553 |
| 2021.3.45f2 | 38 / 38 | 47 | 7 | 15,563 |
| 2022.3.62f3 | 38 / 38 | 51 | 9 | 17,629 |
| 2023.2.22f1 | 38 / 38 | 51 | 9 | 31,114 |
| 6000.0.85f2 | 38 / 38 | 51 | 9 | 32,496 |
| 6000.3.27f2 | 38 / 38 | 51 | 9 | 30,652 |
| 6000.7.0f1 | 38 / 38 | 48 | 9 | 32,022 |
| **Total** | **266 / 266** | **346** | **59** | **178,029** |

All 266 selections returned the same 346 C++ bodies after removing the full PDB scan. On each patch we tested a missing assembly pointer table, a wrong ordinary function name and one wrong generic specialization. All 21 cases stopped without displaying the wrong method or a partial set of native results. In a fourth check with only the native PDB missing, all seven builds still returned the expected C++ body.

For every non-null ordinary and generic slot, a separate test program compared the name, address and size with the previous reader's full PDB scan. All 178,029 slots above and 574,284 slots from two larger Windows builds matched. This measures symbol resolution. Line highlighting still depends on the debug records for each body.

In one of the larger builds, 38 selections in forward and reverse order returned the same 65 C++ bodies and native ranges in each pass. Mean time per selection was 1,862 ms with the original full PDB scan, 373 ms with name and address lookup and 383 ms on the repeat run after removing the scan fallback. These times cover `Il2CppMethodReader.Read` and exclude disassembly, inline discovery and rendering.

## Earlier timings before Windows lookup by name and address

These are elapsed milliseconds per `Il2CppMethodReader.Read` on the small project, with a fresh reader for each selection. Each cell shows the median and 95th percentile. The table lookup ran first. Timings include failed and partial lookups, which can finish early. They exclude disassembly, inline discovery and window rendering.

| Target | Cases | Generated tables, median / p95 | Registration, median / p95 |
| --- | --- | ---: | ---: |
| Android ARM64 | All 273 | 2 / 13 | 60 / 86 |
| Android ARM64 | 224 ordinary | 2 / 4 | 59 / 84 |
| Android ARM64 | 49 generic | 11 / 15 | 72 / 94 |
| Windows x86-64 | All 266 | 2 / 20 | 194 / 235 |
| Windows x86-64 | 217 ordinary | 2 / 4 | 191 / 216 |
| Windows x86-64 | 49 generic | 14 / 23 | 205 / 256 |

Larger builds can take longer. In a separate Unity 6.7 project, one generic method with eight generated bodies took 742 ms on Android and 2,134 ms on Windows to return C++ in a headless run of the inspection workflow. All eight bodies were available on each target. Windows folded the eight bodies into four native addresses.

## Why keep the generated tables?

- The Windows reader gets the function name from the generated pointer table, then verifies its address in the PDB. This also distinguishes shared functions in older builds that omit the method definition index.
- On Bee builds the generated tables can still provide C++ when native registration data or matching symbols are unavailable. This fallback can miss generic bodies.
- Unity 2020.3 needs `global-metadata.dat` to recover the linked method slot from the cached managed assembly. If the surviving overload is ambiguous, the reader stops.

See [how method lookup works](index.md#reading-il2cpp-metadata) for the tested layouts.
