using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace CodegenLens.Editor.Tests
{
    public sealed class Arm64GuideTests
    {
        private static Arm64Guide Guide(params string[] lines)
        {
            var addresses = Enumerable.Range(0, lines.Length).Select(i => $"0x{4096 + i * 4:x}").ToArray();
            return new Arm64Guide(new SourceMethod("Test", 1, string.Join("\n", lines), addresses: addresses));
        }

        [Test]
        public void EverySupportedMnemonicHasAnExplanation()
        {
            var seen = new HashSet<string>();
            foreach (var line in Arm64Samples.Lines)
            {
                var instruction = Arm64Instruction.Parse(line);
                Assert.That(instruction.Supported, Is.True, line);
                Assert.That(instruction.Summary, Is.Not.Empty, line);
                Assert.That(instruction.Detail, Is.Not.Empty, line);
                Assert.That(seen.Add(instruction.Op), Is.True, line);
            }
            Assert.That(seen.Count, Is.EqualTo(188));
        }

        [Test]
        public void OperandsAndLinksFollowTheSelectedInstruction()
        {
            var guide = Guide("ldr s1, [x2]", "fsub s0, s1, s0", "fcmp s0, #0.0", "str s0, [x2]", "b.le 0x1020");
            guide.Select(1);
            Assert.That(guide.Active.Inputs, Is.EqualTo("s1, s0"));
            Assert.That(guide.Active.Output, Is.EqualTo("s0"));
            Assert.That(guide.Uses, Is.EqualTo(new[] { 2, 3 }));
            guide.Select(2);
            Assert.That(guide.From, Is.EqualTo(1));
            Assert.That(guide.Active.Inputs, Is.EqualTo("s0, #0.0"));
            Assert.That(guide.Active.Output, Is.EqualTo("NZCV"));
            Assert.That(guide.Uses, Is.EqualTo(new[] { 4 }));
            guide.Select(3);
            Assert.That(guide.From, Is.EqualTo(1));
            Assert.That(guide.Active.Output, Is.EqualTo("[x2]"));
            guide.Select(4);
            Assert.That(guide.From, Is.EqualTo(2));
            Assert.That(guide.Detail, Does.Contain("unordered"));
        }

        [Test]
        public void ExplanationFollowsOnlyDirectNativeSelections()
        {
            var panes = new MethodPanes();
            var source = new SourceMethod("Source", 11, "a\nb");
            var cpp = new SourceMethod("Body", 32, "a\nb");
            var native = Guide("fsub s0, s1, s0", "fcmp s0, #0.0").Method;
            cpp.LineMap = new[] { 0, 1 }.ToLookup(row => 11 + row);
            native.LineMap = new[] { 0, 1 }.ToLookup(row => 32 + row);
            panes.SetSource(source);
            panes.SetCpp(cpp);
            panes.SetNative(native);
            var inspector = new InstructionInspector();
            inspector.Bind(panes, CodegenTarget.Android);
            Assert.That(inspector.Guide.Active, Is.Null);

            panes.SelectLine(panes.Native, 1);
            inspector.Bind(panes, CodegenTarget.Android);
            Assert.That(inspector.Guide.Active.Op, Is.EqualTo("fsub"));
            Assert.That(panes.Native.HighlightedLines.Single(), Is.EqualTo(1));
            Assert.That(panes.Cpp.HighlightedLines.Single(), Is.EqualTo(32));
            Assert.That(panes.Source.HighlightedLines.Single(), Is.EqualTo(11));
            inspector.Bind(panes, CodegenTarget.Android);
            Assert.That(inspector.Guide.Active.Output, Is.EqualTo("s0"));

            panes.SelectLine(panes.Native, 2);
            inspector.Bind(panes, CodegenTarget.Android);
            Assert.That(inspector.Guide.Active.Op, Is.EqualTo("fcmp"));
            Assert.That(inspector.Guide.From, Is.Zero);
            Assert.That(inspector.Guide.Active.Output, Is.EqualTo("NZCV"));
            Assert.That(panes.Source.HighlightedLines.Single(), Is.EqualTo(12));
            panes.SelectLine(panes.Native, 2);
            inspector.Bind(panes, CodegenTarget.Android);
            Assert.That(inspector.Guide.Active, Is.Null);
            Assert.That(panes.HasSelection, Is.False);
            Assert.That(panes.Native.MatchCount + panes.Cpp.MatchCount + panes.Source.MatchCount, Is.Zero);

            foreach (var pane in new[] { panes.Source, panes.Cpp })
            {
                panes.SelectLine(panes.Native, 1);
                inspector.Bind(panes, CodegenTarget.Android);
                Assert.That(inspector.Guide.Index, Is.Zero);
                panes.SelectLine(pane, pane.Method.FirstLine);
                inspector.Bind(panes, CodegenTarget.Android);
                Assert.That(panes.Native.HighlightedLines.Single(), Is.EqualTo(1));
                Assert.That(inspector.Guide.Active, Is.Null);
            }
        }

        [Test]
        public void DependenciesRespectAliasesAndControlFlow()
        {
            var guide = Guide("mov x1, x0", "add w4, w1, #0x1", "mov w1, wzr", "add x0, x1, x2");
            guide.Select(0);
            Assert.That(guide.Uses, Is.EqualTo(new[] { 1 }));
            foreach (string boundary in new[] { "", "bl 0x1240", "br x4", "unknown x0", "b 0x11a0" })
            {
                guide = Guide("fcmp s1, #0.0", boundary, "b.le 0x1260");
                guide.Select(0);
                Assert.That(guide.Uses, Is.Empty, boundary);
                guide.Select(2);
                Assert.That(guide.From, Is.EqualTo(-1), boundary);
            }
            guide = Guide("cbz x0, 0x1008", "fcmp s0, #0.0", "b.le 0x1010");
            guide.Select(2);
            Assert.That(guide.From, Is.EqualTo(-1));
        }

        [Test]
        public void MemoryWidthIndexingAndRegisterUpdates()
        {
            var ldr = Arm64Instruction.Parse("ldr x8, [x10, w11, sxtw #3]");
            Assert.That(ldr.Args.Length, Is.EqualTo(2));
            Assert.That(ldr.Detail, Does.Contain("signed 32-bit w11"));
            Assert.That(ldr.Format, Is.EqualTo("8 bytes"));
            Assert.That(Arm64Instruction.Parse("ldr q0, [x1]").Format, Is.EqualTo("16 bytes"));
            Assert.That(Arm64Instruction.Parse("ldrsb x1, [x2]").Detail, Does.Contain("sign-extend"));
            Assert.That(Arm64Instruction.Parse("ldursh x1, [x2, #-2]").Detail, Does.Contain("sign-extend"));
            Assert.That(Arm64Instruction.Parse("ldurh w1, [x2, #-2]").Detail, Does.Contain("zero-extend"));
            var push = Arm64Instruction.Parse("stp x29, x30, [sp, #-0x10]!");
            Assert.That(push.Detail, Does.StartWith("First set sp to sp − 16"));
            Assert.That(push.Output, Does.EndWith(", sp"));
            var pop = Arm64Instruction.Parse("ldp x29, x30, [sp], #0x10");
            Assert.That(pop.Detail, Does.Contain("Then add 16 to sp"));
            Assert.That(pop.Output, Is.EqualTo("x29, x30, sp"));
            Assert.That(Arm64Instruction.Parse("ld1r { v3.4s }, [x2], #4").Format, Is.EqualTo("4 bytes"));
        }

        [Test]
        public void InspectorKeepsCodeSpaceStableAndResetsOnLocationChange()
        {
            var inspector = new InstructionInspector();
            var first = Guide("ldr s1, [x2]", "fsub s0, s1, s0").Method;
            var panes = new MethodPanes();
            panes.SetNative(first);
            inspector.Bind(panes, CodegenTarget.Android);
            Assert.That(inspector.Guide.Active, Is.Null);
            panes.SelectLine(panes.Native, 2);
            inspector.Bind(panes, CodegenTarget.Android);
            Assert.That(inspector.Guide.Index, Is.EqualTo(1));
            foreach (int height in new[] { 42, 57, 110, 136, 220, 302, 600 })
            {
                var viewport = new Rect(0, 40, 530, height);
                var dock = inspector.Reserve(ref viewport);
                Assert.That(viewport.height, Is.GreaterThanOrEqualTo(30));
                Assert.That(viewport.yMax, Is.EqualTo(dock.yMin));
                Assert.That(dock.yMax, Is.EqualTo(40 + height));
                var other = new Rect(0, 40, 530, height);
                panes.SelectLine(panes.Native, 1);
                inspector.Bind(panes, CodegenTarget.Android);
                Assert.That(inspector.Reserve(ref other).height, Is.EqualTo(dock.height));
                panes.SelectLine(panes.Native, 2);
                inspector.Bind(panes, CodegenTarget.Android);
            }
            panes.SetNative(Guide("ret").Method);
            inspector.Bind(panes, CodegenTarget.Android);
            Assert.That(inspector.Guide.Active, Is.Null);
            panes.SelectLine(panes.Native, 1);
            inspector.Bind(panes, CodegenTarget.Android);
            Assert.That(inspector.Guide.Active.Op, Is.EqualTo("ret"));
            inspector.Bind(null, CodegenTarget.Android);
            Assert.That(inspector.Guide, Is.Null);
        }

        [Test]
        public void IntegerBranchesShowOperandOrderAndSignedness()
        {
            var guide = Guide("cmp w8, #0x10", "str w0, [sp]", "b.lo 0x1024");
            guide.Select(2);
            Assert.That(guide.Detail, Does.Contain("w8 < 16 (unsigned)"));
            Assert.That(guide.From, Is.EqualTo(0));
            guide = Guide("cmp w8, w9", "b.ge 0x1024");
            guide.Select(1);
            Assert.That(guide.Detail, Does.Contain("w8 ≥ w9 (signed)"));
        }

        [Test]
        public void ChangingSelectionClearsPreviousOperandLinks()
        {
            var guide = Guide("fsub s0, s1, s0", "fcmp s0, #0.0", "b.le 0x1020", "unknown");
            guide.Select(1);
            Assert.That(guide.From, Is.Zero);
            Assert.That(guide.Uses, Is.EqualTo(new[] { 2 }));
            guide.Select(3);
            Assert.That(guide.Active.Supported, Is.False);
            Assert.That(guide.From, Is.EqualTo(-1));
            Assert.That(guide.Uses, Is.Empty);
            guide.Select(-1);
            Assert.That(guide.Active, Is.Null);
            Assert.That(guide.Detail, Is.Null);
        }

        [Test]
        public void FormatsAndFallbacks()
        {
            var vector = Arm64Instruction.Parse("fsub v0.4s, v0.4s, v5.4s");
            Assert.That(vector.Format, Is.EqualTo("4 × 32-bit"));
            Assert.That(Arm64Instruction.Parse("mov w2, #0x2 // =2").Args[1], Is.EqualTo("#0x2"));
            Assert.That(Arm64Instruction.Parse("b.ne 0x1040 <symbol+0x40>").Target, Is.EqualTo("0x1040"));
            Assert.That(Arm64Instruction.Parse("mystery x1").Supported, Is.False);
            Assert.That(Arm64Instruction.Parse("ldr w0, [x1").Supported, Is.False);
            Assert.That(Arm64Instruction.Parse("fsub s0").Supported, Is.False);
            Assert.That(Arm64Instruction.Parse(""), Is.Null);
        }
    }
}
