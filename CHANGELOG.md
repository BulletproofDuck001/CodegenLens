# Changelog

## [0.1.0] - Unreleased

### Added

- Inspect C# methods and property accessors alongside generated IL2CPP C++ and native instructions in the Unity Editor.
- Read Android ARM64 and Windows x86-64 builds directly from the open project's `Library` folder, including Unity 2020.3 build caches.
- Select a line in any pane to highlight related code in the other two. C# selections include the full multiline statement.
- Enable `EmitSourceMapping` for future builds and see when an existing build lacks source mappings.
- Compare generic specializations, standalone functions and copies inlined into callers.
- Find Android ARM64 and Windows x86-64 method bodies through native IL2CPP registration, including methods on generic types and shared implementations across the tested Unity 2020.3 through 6.7 builds.
- Look up Windows functions by generated name and registered address to avoid scanning the entire PDB on each selection. Keep distinct C++ bodies when the linker gives them the same address.
- Click an instruction to inspect its operands, see what it reads and writes, and follow nearby register and flag dependencies.

### Known limitations

- C# highlighting requires Unity source mappings. Native debug symbols can still link C++ and disassembly without them.
- Compiler optimizations can merge or omit line mappings. A source line can have no matching instructions even when the method has native code.
