using System;
using System.IO;
using System.Text;
using Mono.Cecil;

namespace CodegenLens.Editor.Tests
{
    internal static class Il2CppMetadataFixture
    {
        public static MethodDefinition AddMethod(ModuleDefinition module, uint row)
        {
            var type = module.GetType("Demo.Worker");
            if (type == null)
            {
                type = new TypeDefinition("Demo", "Worker", TypeAttributes.Public, module.TypeSystem.Object)
                {
                    MetadataToken = new MetadataToken(TokenType.TypeDef, 1)
                };
                module.Types.Add(type);
            }
            var method = new MethodDefinition("Run", MethodAttributes.Public, module.TypeSystem.Void)
            {
                MetadataToken = new MetadataToken(TokenType.Method, row)
            };
            type.Methods.Add(method);
            return method;
        }

        public static void CreateMetadata(string path, int invokerWidth = 1, int invoker = 3,
            byte sharedSlot = 1)
        {
            using var stream = File.Create(path);
            using var writer = new BinaryWriter(stream);
            writer.Write(0xFAB11BAFu);
            writer.Write(112);
            writer.Write(548);
            stream.Position = 548;

            void Table(int section, int count, params byte[] bytes)
            {
                int start = (int)stream.Position;
                stream.Position = 8 + 12 * section;
                writer.Write(start);
                writer.Write(bytes.Length);
                writer.Write(count);
                stream.Position = start;
                writer.Write(bytes);
            }

            const string names = "\0First.dll\0Example.dll\0Worker\0Demo\0Run\0";
            byte Name(string value) => (byte)names.IndexOf(value, StringComparison.Ordinal);
            Table(2, 6, Encoding.UTF8.GetBytes(names));
            var methods = new byte[3 * 17];
            methods[0] = methods[17] = methods[34] = Name("Run");
            methods[17 + 4] = methods[34 + 4] = 1;
            Table(6, 3, methods);
            var types = new byte[2 * 47];
            types[0] = types[47] = Name("Worker");
            types[4] = types[47 + 4] = Name("Demo");
            Table(20, 2, types);
            var images = new byte[2 * 61];
            images[0] = Name("First.dll");
            images[9] = 1;
            images[61] = Name("Example.dll");
            images[61 + 8] = images[61 + 9] = images[61 + 60] = 1;
            Table(23, 2, images);
            Table(34, 1, 1, 0);
            Table(35, 1, 2, 1);
            Table(36, 1, 1, 0, 2);

            var regular = new byte[2 * (2 + invokerWidth)];
            regular[1] = sharedSlot;
            Array.Copy(BitConverter.GetBytes(-1), 0, regular, 2, invokerWidth);
            regular[2 + invokerWidth] = 1;
            regular[3 + invokerWidth] = sharedSlot;
            Array.Copy(BitConverter.GetBytes(invoker), 0, regular, 4 + invokerWidth, invokerWidth);
            Table(37, 2, regular);
            var adjusted = new byte[3 + invokerWidth];
            adjusted[0] = adjusted[1] = adjusted[2] = 2;
            Table(38, 1, adjusted);
        }
    }
}
