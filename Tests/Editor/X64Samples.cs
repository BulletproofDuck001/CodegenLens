namespace CodegenLens.Editor.Tests
{
    internal static class X64Samples
    {
        public static readonly string[] Lines =
        {
            "add cl,2", "addps xmm0,xmm1", "addsd xmm0,xmm1",
            "addss xmm0,xmm1", "and bl,1", "andps xmm6,xmmword ptr [rbx+20h]",
            "bt edi,8", "btr eax,1Fh", "bts esi,7",
            "call 0000000180001234", "cdq", "cdqe",
            "cmova eax,edx", "cmovae edi,esi", "cmovbe di,ax",
            "cmove ax,cx", "cmovg edx,ecx", "cmovge eax,edx",
            "cmovl edx,ecx", "cmovle rax,rsi", "cmovne cx,ax",
            "cmovns rcx,rax", "cmovs eax,edi", "cmp dl,1",
            "comisd xmm0,xmm1", "comiss xmm0,xmm1", "cqo",
            "cvtdq2pd xmm0,xmm0", "cvtdq2ps xmm0,xmm0", "cvtpd2ps xmm0,xmm0",
            "cvtps2pd xmm0,xmm6", "cvtsd2ss xmm0,xmm0", "cvtsi2sd xmm0,rax",
            "cvtss2sd xmm0,xmm0", "cvttsd2si rax,xmm0", "cvttss2si eax,xmm0",
            "dec ax", "div eax,r8d", "divsd xmm0,xmm1",
            "divss xmm6,xmm0", "idiv eax,edi", "imul r8d",
            "inc ax", "int 3", "ja 0000000180001234",
            "jae 0000000180001234", "jb 0000000180001234", "jbe 0000000180001234",
            "je 0000000180001234", "jg 0000000180001234", "jge 0000000180001234",
            "jl 0000000180001234", "jle 0000000180001234", "jmp 0000000180001234",
            "jne 0000000180001234", "jns 0000000180001234", "jp 0000000180001234",
            "js 0000000180001234", "lea r9,[rbp]", "lock cmpxchg qword ptr [rcx],r8",
            "maxss xmm9,xmm0", "minss xmm8,xmm0", "mov al,1",
            "movaps xmm6,xmm0", "movd xmm0,ecx", "movdqa xmmword ptr [rbp],xmm0",
            "movq xmm6,r8", "movsd xmm0,xmm8", "movss xmm1,xmm0",
            "movsx rbp,r8w", "movsxd r8,ebx", "movups xmm0,xmmword ptr [r8]",
            "movzx eax,cx", "mul eax,r8d", "mulps xmm0,xmmword ptr [rbx+20h]",
            "mulsd xmm0,xmm1", "mulss xmm0,xmm1", "neg al",
            "nop", "not r8", "or bl,3",
            "pop rbx", "psrldq xmm0,8", "push rbx",
            "rep stos word ptr [rdi]", "ret", "sar eax,1",
            "sbb dl,dl", "seta al", "setae al",
            "setb al", "setbe al", "sete al",
            "setg al", "setge cl", "setl cl",
            "setne al", "setns al", "shl r8,4",
            "shr r8,3", "shufps xmm0,xmm0,55h", "sqrtsd xmm0,xmm1",
            "sub r9,2", "subps xmm0,xmm1", "subsd xmm0,xmm1",
            "subss xmm0,xmm1", "test dl,2", "ucomisd xmm0,xmm1",
            "ucomiss xmm6,xmm8", "unpcklpd xmm1,xmm2", "unpcklps xmm1,xmm0",
            "xor al,1", "xorps xmm0,xmm0"
        };
    }
}
