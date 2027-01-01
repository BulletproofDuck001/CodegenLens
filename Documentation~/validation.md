# Method lookup validation

The benchmark measures how often Codegen Lens can find **every implementation** of a selected method. Line highlighting has a separate dependency on Unity source markers and the native compiler's debug information.

## Test setup

The same small C# project was built in Release with IL2CPP and `EmitSourceMapping` for Android ARM64 and Windows x86-64 on a Windows host. The tests include overloads, nested types, methods on generic types, generic methods, shared bodies and methods whose managed row changed after linking. All 146 Edit Mode tests passed in each of the seven Editors. The checks ran headlessly.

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

## Time to find generated C++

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

- Older Windows builds can have several C++ functions at one address and no method definition index in the generated body. Codegen Lens uses the exact pointer table slot to select a symbol, then verifies its address.
- On Bee builds the generated tables can still provide C++ when native registration data or matching symbols are unavailable. This fallback can miss generic bodies.
- Unity 2020.3 needs `global-metadata.dat` to recover the linked method slot from the cached managed assembly. If the surviving overload is ambiguous, the reader stops.

See [how method lookup works](index.md#reading-il2cpp-metadata) for the tested layouts.
