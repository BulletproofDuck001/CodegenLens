using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace CodegenLens.Editor.Tests
{
    public sealed class X64GuideTests
    {
        private static X64Guide Guide(params string[] lines)
        {
            var addresses = Enumerable.Range(0, lines.Length).Select(i => $"0x{0x180001000L + 4 * i:x}").ToArray();
            return new X64Guide(new SourceMethod("Test", 1, string.Join("\n", lines), addresses: addresses));
        }

        [Test]
        public void ObservedDumpbinFormsHaveOperandDetails()
        {
            var seen = new HashSet<string>();
            foreach (string line in X64Samples.Lines)
            {
                var item = X64Instruction.Parse(line);
                Assert.That(item.Supported, Is.True, line);
                Assert.That(item.Summary, Is.Not.Empty, line);
                Assert.That(item.Detail, Is.Not.Empty, line);
                Assert.That(seen.Add(item.Op), Is.True, line);
            }
            Assert.That(seen.Count, Is.EqualTo(113));
        }

        [Test]
        public void IntelSyntaxUsesDestinationFirstAndPreservesSymbols()
        {
            var load = X64Instruction.Parse("  mov         rax,qword ptr [rbx+18h]");
            Assert.That(load.Inputs, Is.EqualTo("qword ptr [rbx+18h]"));
            Assert.That(load.Output, Is.EqualTo("rax"));
            Assert.That(load.Detail, Does.Contain("8 bytes"));
            Assert.That(load.Detail, Does.Contain("rbx + 24"));
            var store = X64Instruction.Parse("mov dword ptr [rax+8],ecx");
            Assert.That(store.Output, Is.EqualTo("dword ptr [rax+8]"));
            Assert.That(store.Detail, Does.Contain("4 bytes"));
            Assert.That(X64Instruction.Parse("lea eax,[r8+rax*2]").Detail, Does.Contain("No memory"));
            Assert.That(X64Instruction.Parse("movzx eax,byte ptr [rbx+24h]").Format, Is.EqualTo("8 → 32 bits"));
            Assert.That(X64Instruction.Parse("movsxd rax,ecx").Detail, Does.Contain("sign bit"));
            Assert.That(X64Instruction.Parse("call ?Sample@@YAXPEA_K@Z").Detail, Does.Contain("?Sample@@YAXPEA_K@Z"));
            Assert.That(X64Instruction.Parse("lock cmpxchg qword ptr [rcx],r8").Inputs, Does.Contain("rax"));
            Assert.That(X64Instruction.Parse("idiv eax,edi").Detail, Does.Contain("edx:eax"));
            Assert.That(X64Instruction.Parse("mul rax,rbx").Output, Does.Contain("rdx:rax"));
        }

        [Test]
        public void StoresReadAddressAndDataWithoutReplacingTheBase()
        {
            var guide = Guide("mov rax,qword ptr [rbx+18h]", "xorps xmm0,xmm0", "xor ecx,ecx",
                "movups xmmword ptr [rsp+20h],xmm0", "mov qword ptr [rax],rcx",
                "mov dword ptr [rax+8],ecx", "xor eax,eax", "mov edx,eax");
            guide.Select(0);
            Assert.That(guide.Uses, Is.EqualTo(new[] { 4, 5 }));
            guide.Select(1);
            Assert.That(guide.Uses, Is.EqualTo(new[] { 3 }));
            Assert.That(guide.Active.Inputs, Is.Empty);
            guide.Select(2);
            Assert.That(guide.Uses, Is.EqualTo(new[] { 4, 5 }));
            guide.Select(4);
            Assert.That(guide.From, Is.EqualTo(2));
            guide.Select(5);
            Assert.That(guide.From, Is.EqualTo(2));
            guide.Select(6);
            Assert.That(guide.Uses, Is.EqualTo(new[] { 7 }));
        }

        [Test]
        public void HighAndLowBytesAreIndependentUntilAFullWrite()
        {
            var guide = Guide("mov AH,1", "mov al,2", "movzx edx,ah", "movzx edi,AL", "mov ecx,eax", "xor eax,eax", "mov ebx,eax");
            guide.Select(0);
            Assert.That(guide.Uses, Is.EqualTo(new[] { 2, 4 }));
            guide.Select(1);
            Assert.That(guide.Uses, Is.EqualTo(new[] { 3, 4 }));
            guide = Guide("mov rax,rcx", "mov ah,cl", "mov qword ptr [rbx],rax");
            guide.Select(2);
            Assert.That(guide.From, Is.EqualTo(-1));
        }

        [Test]
        public void IntegerOperandsDistinguishInputsFromWrites()
        {
            var guide = Guide("add al,1", "imul eax,ecx,49Dh", "xor r9d,r9d");
            guide.Select(0);
            Assert.That(guide.Active.Inputs, Is.EqualTo("al, 1"));
            Assert.That(guide.Active.Output, Is.EqualTo("al, flags"));
            guide.Select(1);
            Assert.That(guide.Active.Inputs, Is.EqualTo("ecx, 49Dh"));
            Assert.That(guide.Active.Output, Is.EqualTo("eax, CF, OF"));
            Assert.That(guide.Detail, Does.Contain("1181"));
            guide.Select(2);
            Assert.That(guide.Active.Inputs, Is.Empty);
            Assert.That(guide.Active.Output, Is.EqualTo("r9d, flags"));
        }

        [Test]
        public void ComparisonsDriveBranchesConditionalMovesAndBytes()
        {
            var guide = Guide("cmp eax,1", "mov r8,rdx", "cmovl r10d,ecx", "setb dl", "ja 000000018000101C");
            guide.Select(0);
            Assert.That(guide.Uses, Is.EqualTo(new[] { 2, 3, 4 }));
            guide.Select(2);
            Assert.That(guide.Detail, Does.Contain("eax < 1 (signed)"));
            guide.Select(3);
            Assert.That(guide.Detail, Does.Contain("eax < 1 (unsigned)"));
            guide.Select(4);
            Assert.That(guide.From, Is.Zero);
            Assert.That(guide.Active.Target, Is.EqualTo("0x18000101c"));
        }

        [Test]
        public void FlagLinksRespectPartialUpdatesAndUnknownResults()
        {
            var guide = Guide("cmp eax,5", "inc rbx", "jb 0000000180002000");
            guide.Select(2);
            Assert.That(guide.From, Is.Zero);
            guide = Guide("cmp eax,5", "inc rbx", "jbe 0000000180002000");
            guide.Select(2);
            Assert.That(guide.From, Is.EqualTo(-1));
            guide = Guide("cmp eax,5", "imul eax,ebx", "jne 0000000180002000");
            guide.Select(2);
            Assert.That(guide.From, Is.EqualTo(-1));
            guide = Guide("test rax,rax", "je 0000000180002000");
            guide.Select(1);
            Assert.That(guide.Detail, Does.Contain("rax is zero"));
        }

        [Test]
        public void VectorOperandsShowLaneWidthsAndUnorderedComparisons()
        {
            var guide = Guide("subss xmm1,dword ptr [rbx+8]", "movss dword ptr [rdx],xmm1",
                "addsd xmm3,xmm2", "addss xmm4,xmm1", "ucomiss xmm0,xmm2", "jp 0000000180003000");
            guide.Select(0);
            Assert.That(guide.Active.Inputs, Is.EqualTo("xmm1, dword ptr [rbx+8]"));
            Assert.That(guide.Active.Output, Is.EqualTo("xmm1"));
            guide.Select(1);
            Assert.That(guide.From, Is.Zero);
            Assert.That(guide.Active.Output, Is.EqualTo("dword ptr [rdx]"));
            Assert.That(guide.At(2).Format, Is.EqualTo("float64"));
            Assert.That(guide.At(3).Format, Is.EqualTo("float32"));
            guide.Select(5);
            Assert.That(guide.From, Is.EqualTo(4));
            Assert.That(guide.Detail, Does.Contain("NaN"));
            Assert.That(X64Instruction.Parse("shufps xmm0,xmm1,0D2h").Detail, Does.Contain("lanes 2, 0"));
            Assert.That(X64Instruction.Parse("cvttss2si eax,xmm0").Detail, Does.Contain("toward zero"));
        }

        [Test]
        public void LinksStopAtGapsJoinsTransfersAndOverwrites()
        {
            foreach (string middle in new[] { "…", "call SomeFunc", "jmp rax", "ret", "unknown r9", "mov eax,ecx" })
            {
                var guide = Guide("mov rax,r9", middle, "mov [rsp],rax");
                guide.Select(0);
                Assert.That(guide.Uses.Contains(2), Is.False, middle);
                guide.Select(2);
                Assert.That(guide.From, Is.EqualTo(middle == "mov eax,ecx" ? 1 : -1), middle);
            }
            var join = Guide("jne 0000000180001008", "cmp eax,0", "sete dl");
            join.Select(2);
            Assert.That(join.From, Is.EqualTo(-1));
            Assert.That(X64Instruction.Parse("mov eax,[rbx").Supported, Is.False);
            Assert.That(X64Instruction.Parse("subss xmm0").Supported, Is.False);
            Assert.That(X64Instruction.Parse("…"), Is.Null);
        }

#if UNITY_EDITOR_WIN
        [Test]
        public void InspectorFollowsNativeClicksWithAndWithoutSourceMappings()
        {
            var panes = new MethodPanes();
            var cpp = new SourceMethod("Generated", 44, "a");
            var native = Guide("mov ecx,1", "add eax,ecx").Method;
            cpp.LineMap = new[] { 0 }.ToLookup(i => 12);
            native.LineMap = new[] { 1 }.ToLookup(i => 44);
            panes.SetSource(new SourceMethod("Source", 12, "b"));
            panes.SetCpp(cpp);
            panes.SetNative(native);
            var inspector = new InstructionInspector();
            void Bind() => inspector.Bind(panes, CodegenTarget.Windows);
            Bind();
            Assert.That(inspector.Guide.Active, Is.Null);
            panes.SelectLine(panes.Native, 2);
            Bind();
            Assert.That(inspector.Guide.Active.Op, Is.EqualTo("add"));
            Assert.That(panes.Source.HighlightedLines.Single(), Is.EqualTo(12));
            Assert.That(panes.Cpp.HighlightedLines.Single(), Is.EqualTo(44));
            Bind();
            Assert.That(inspector.Guide.Active.Inputs, Is.EqualTo("eax, ecx"));
            Assert.That(inspector.Guide.Active.Output, Is.EqualTo("eax, flags"));
            panes.SelectLine(panes.Native, 2);
            Bind();
            Assert.That(inspector.Guide.Active, Is.Null);
            panes.SelectLine(panes.Native, 1);
            Bind();
            Assert.That(inspector.Guide.Active.Op, Is.EqualTo("mov"));
            Assert.That(panes.Source.MatchCount, Is.Zero);
            panes.SelectLine(panes.Source, 12);
            Bind();
            Assert.That(inspector.Guide.Active, Is.Null);
            Assert.That(panes.Native.HighlightedLines.Single(), Is.EqualTo(2));
            inspector.Bind(panes, CodegenTarget.Android);
            Assert.That(inspector.Guide, Is.TypeOf<Arm64Guide>());
        }
#endif
    }
}
