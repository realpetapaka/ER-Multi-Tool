using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace EldenRingFPSUnlockAndMore.Tests
{
    [TestClass]
    public class PatternMatcherTests
    {
        [TestMethod]
        public void FindsAtStart()
        {
            Assert.AreEqual(0L, PatternMatcher.IndexOf(new byte[] { 0x48, 0x8B, 0x05, 0x00 }, "48 8B"));
        }

        [TestMethod]
        public void FindsAtLastPosition()
        {
            Assert.AreEqual(2L, PatternMatcher.IndexOf(new byte[] { 0x00, 0x01, 0xEB, 0xFE }, "EB FE"));
        }

        [TestMethod]
        public void FindsWholeBuffer()
        {
            Assert.AreEqual(0L, PatternMatcher.IndexOf(new byte[] { 0xC7, 0x43 }, "C7 43"));
        }

        [TestMethod]
        public void WildcardsMatchAnything()
        {
            byte[] data = { 0x90, 0x80, 0xBB, 0x88, 0x04, 0x00, 0x00, 0x00, 0x44 };
            Assert.AreEqual(1L, PatternMatcher.IndexOf(data, "80 BB ?? ?? ?? ?? 00 44"));
        }

        [TestMethod]
        public void ReturnsMinusOneWhenMissing()
        {
            Assert.AreEqual(-1L, PatternMatcher.IndexOf(new byte[] { 0x01, 0x02, 0x03 }, "02 04"));
            Assert.AreEqual(-1L, PatternMatcher.IndexOf(new byte[] { 0x01 }, "01 02"));
        }

        [TestMethod]
        public void TimescalePatternMatchesDocumentedCode()
        {
            // 1.2.0.0: mov rax,[rip+X]; movss xmm1,[rax+2D4]; mulss xmm1,[rax+270]
            byte[] code = { 0xE8, 0xB1, 0x19, 0x0A, 0x01, 0x48, 0x8B, 0x05, 0xF2, 0x73, 0x70, 0x03, 0xF3, 0x0F, 0x10, 0x88, 0xD4, 0x02, 0x00, 0x00, 0xF3, 0x0F, 0x59, 0x88, 0x70, 0x02, 0x00, 0x00 };
            Assert.AreEqual(1, PatternMatcher.Count(code, GameData.PATTERN_TIMESCALE));
            // the same load followed by something other than the mulss is not the game speed
            code[22] = 0x58;
            Assert.AreEqual(0, PatternMatcher.Count(code, GameData.PATTERN_TIMESCALE));
        }

        [TestMethod]
        public void DeathPenaltyOffsetPointsAtCall()
        {
            // 1.2.1.0: mov r8b,1; mov rdx,rbx; call DecreaseRunes; mov rbx,[rsp+20]; xor al,al; add rsp,28; ret
            byte[] code = { 0x41, 0xB0, 0x01, 0x48, 0x8B, 0xD3, 0xE8, 0xAA, 0xB6, 0x05, 0x00, 0x48, 0x8B, 0x5C, 0x24, 0x20, 0x32, 0xC0, 0x48, 0x83, 0xC4, 0x28, 0xC3 };
            long index = PatternMatcher.IndexOf(code, GameData.PATTERN_DEATHPENALTY);
            Assert.AreEqual(0L, index);
            Assert.AreEqual(0xE8, code[index + GameData.PATTERN_DEATHPENALTY_OFFSET]);
        }

        // bytes logged from eldenring.exe 2.7.2.0
        private static readonly byte[] RunesLossRight = { 0x41, 0xB0, 0x01, 0x48, 0x8B, 0xD3, 0xE8, 0x4A, 0x71, 0x06, 0x00, 0x48, 0x8B, 0x5C, 0x24, 0x20, 0x32, 0xC0, 0x48, 0x83, 0xC4, 0x28, 0xC3 }; // +0x59626B, the original code
        private static readonly byte[] RunesLossWrong = { 0x41, 0x8B, 0x01, 0x48, 0x8B, 0xCB, 0xE8, 0x8F, 0xB4, 0xF9, 0xFF, 0x48, 0x85, 0xC0, 0x75, 0x04, 0x32, 0xC0, 0xEB, 0x02, 0xB0, 0x01 }; // +0x1483AA6, uses the call's result

        [TestMethod]
        public void DeathPenaltyPatternSkipsUnrelatedCodeOn2720()
        {
            Assert.AreEqual(0L, PatternMatcher.IndexOf(RunesLossRight, GameData.PATTERN_DEATHPENALTY));
            Assert.AreEqual(-1L, PatternMatcher.IndexOf(RunesLossWrong, GameData.PATTERN_DEATHPENALTY));
        }

        [TestMethod]
        public void DeathPenaltyPatternMissesPatchedCode()
        {
            byte[] patched = (byte[])RunesLossRight.Clone();
            for (int i = 0; i < GameData.PATCH_DEATHPENALTY_INSTRUCTION_LENGTH; i++)
                patched[GameData.PATTERN_DEATHPENALTY_OFFSET + i] = GameData.PATCH_DEATHPENALTY_ENABLE[i];
            Assert.AreEqual(-1L, PatternMatcher.IndexOf(patched, GameData.PATTERN_DEATHPENALTY));
        }

        [TestMethod]
        public void BothGameSpeedCopiesOn2720LeadToTheSamePointer()
        {
            long[] matchAt = { 0xDECA6F, 0xDED58F };
            byte[][] code = { new byte[] { 0x48, 0x8B, 0x05, 0x02, 0x41, 0x7A, 0x03, 0xF3, 0x0F, 0x10, 0x88, 0xCC, 0x02, 0x00, 0x00, 0xF3, 0x0F, 0x59, 0x88, 0x68, 0x02, 0x00, 0x00 }, new byte[] { 0x48, 0x8B, 0x05, 0xE2, 0x35, 0x7A, 0x03, 0xF3, 0x0F, 0x10, 0x88, 0xCC, 0x02, 0x00, 0x00, 0xF3, 0x0F, 0x59, 0x88, 0x68, 0x02, 0x00, 0x00 } };
            for (int i = 0; i < 2; i++)
            {
                Assert.AreEqual(0L, PatternMatcher.IndexOf(code[i], GameData.PATTERN_TIMESCALE));
                long operand = matchAt[i] + GameData.PATTERN_TIMESCALE_OFFSET;
                int rel = BitConverter.ToInt32(code[i], GameData.PATTERN_TIMESCALE_OFFSET);
                Assert.AreEqual(0x4590B78L, CaveMath.RipTarget(operand, rel));
                Assert.AreEqual(0x2CC, BitConverter.ToInt32(code[i], GameData.PATTERN_TIMESCALE_OFFSET + GameData.PATTERN_TIMESCALE_POINTER_OFFSET));
            }
        }

        [TestMethod]
        public void WidescreenScalingPatternOn2720()
        {
            // from eldenring.exe 2.7.2.0, +0x19EF144: mov eax,[r12+rcx*8+3E0]; test eax,eax; je; mov r10d,[r12+rcx*8+3E4]; test r10d,r10d; je
            byte[] code = { 0x41, 0x8B, 0x84, 0xCC, 0xE0, 0x03, 0x00, 0x00, 0x85, 0xC0, 0x74, 0x4F, 0x45, 0x8B, 0x94, 0xCC, 0xE4, 0x03, 0x00, 0x00, 0x45, 0x85, 0xD2, 0x74, 0x42 };
            long index = PatternMatcher.IndexOf(code, GameData.PATTERN_RESOLUTION_SCALING_FIX);
            Assert.AreEqual(8L, index);
            Assert.AreEqual(GameData.PATCH_RESOLUTION_SCALING_FIX_DISABLE[0], code[index + GameData.PATTERN_RESOLUTION_SCALING_FIX_OFFSET]);
        }

        [TestMethod]
        public void CountsMatchesUpToLimit()
        {
            byte[] data = { 0xE8, 0x01, 0xE8, 0x02, 0xE8, 0x03 };
            Assert.AreEqual(0, PatternMatcher.Count(data, "E8 04"));
            Assert.AreEqual(1, PatternMatcher.Count(data, "E8 02"));
            Assert.AreEqual(2, PatternMatcher.Count(data, "E8 ??"));
            Assert.AreEqual(3, PatternMatcher.Count(data, "E8 ??", 10));
        }

        [TestMethod]
        public void FindsAllMatchIndices()
        {
            CollectionAssert.AreEqual(new List<long> { 0, 2, 4 }, PatternMatcher.FindAll(new byte[] { 0xE8, 0x01, 0xE8, 0x02, 0xE8, 0x03 }, "E8 ??", 8));
        }

        [TestMethod]
        public void ContextIsClippedAndMarked()
        {
            byte[] data = { 0x00, 0x01, 0x02, 0x03, 0x04 };
            Assert.AreEqual("01 02 | 03 04", PatternMatcher.Context(data, 3, 2, 2));
            Assert.AreEqual("| 00 01", PatternMatcher.Context(data, 0, 8, 2));
            Assert.AreEqual("03 | 04", PatternMatcher.Context(data, 4, 1, 8));
        }

        [TestMethod]
        public void CountsOverlappingMatches()
        {
            Assert.AreEqual(3, PatternMatcher.Count(new byte[] { 0x90, 0x90, 0x90, 0x90 }, "90 90", 10));
        }

        [TestMethod]
        public void RejectsEmptyPattern()
        {
            Assert.ThrowsException<ArgumentException>(() => PatternMatcher.IndexOf(new byte[] { 0x01 }, " "));
        }

        [TestMethod]
        public void GamePatternsParse()
        {
            foreach (string pattern in new[]
            {
                "C7 ?? ?? ?? 88 88 3C EB",
                "89 73 ?? C7 ?? ?? ?? ?? ?? ?? EB ?? 89 73",
                "EB ?? C7 ?? ?? 3C 00 00 00 C7 ?? ?? 01 00 00 00",
                "80 BB ?? ?? ?? ?? 00 44 ?? ?? E0 F3 44 ?? ?? ?? ?? ?? ?? ?? 45",
            })
            {
                PatternMatcher.Parse(pattern, out byte[] bytes, out string mask);
                Assert.AreEqual(bytes.Length, mask.Length);
            }
        }
    }

    [TestClass]
    public class CaveMathTests
    {
        [TestMethod]
        public void JumpForward()
        {
            // E9 rel32 at 0x1000 to 0x2000: rel = 0x2000 - 0x1005
            Assert.AreEqual(0x0FFB, CaveMath.RelativeJump(0x1000, 0x2000));
        }

        [TestMethod]
        public void JumpBackward()
        {
            Assert.AreEqual(-0x1005, CaveMath.RelativeJump(0x2000, 0x1000));
        }

        [TestMethod]
        public void JumpWithNopsPadsToLength()
        {
            byte[] jmp = CaveMath.JumpWithNops(0x7FF700001000, 0x7FF700000000, 7);
            CollectionAssert.AreEqual(new byte[] { 0xE9, 0xFB, 0xEF, 0xFF, 0xFF, 0x90, 0x90 }, jmp);
        }

        [TestMethod]
        public void JumpOutOfRangeThrows()
        {
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => CaveMath.RelativeJump(0, 0x100000000));
        }

        [TestMethod]
        public void FovCaveRoundTrip()
        {
            // instruction overwritten with a jump to the cave, the cave ends with a jump back behind the overwritten 7 bytes
            long instruction = 0x7FF709FD0DF9, cave = 0x7FF6F0000000;
            int shellcode = 8, overwrite = 7;
            int toCave = CaveMath.RelativeJump(instruction, cave);
            Assert.AreEqual(cave, instruction + 5 + toCave);
            long jumpBack = cave + shellcode + overwrite;
            int back = CaveMath.RelativeJump(jumpBack, instruction + overwrite);
            Assert.AreEqual(instruction + overwrite, jumpBack + 5 + back);
        }

        [TestMethod]
        public void RipRelativeOperand()
        {
            // mulss xmm0,[rip+rel32]: the operand sits at cave+4 and RIP is cave+8 when it executes
            long cave = 0x10000, data = 0x20000;
            Assert.AreEqual((int)(data - (cave + 8)), CaveMath.RipRelative(cave + 4, data));
        }
    }

    [TestClass]
    public class PatchChecksTests
    {
        [TestMethod]
        public void DefaultFrameTick()
        {
            Assert.IsTrue(PatchChecks.IsDefaultFrameTick(BitConverter.ToSingle(new byte[] { 0x89, 0x88, 0x88, 0x3C }, 0)));
            Assert.IsTrue(PatchChecks.IsDefaultFrameTick(BitConverter.ToSingle(new byte[] { 0x90, 0x88, 0x88, 0x3C }, 0)));
            Assert.IsFalse(PatchChecks.IsDefaultFrameTick(1f / 144f));
            Assert.IsFalse(PatchChecks.IsDefaultFrameTick(float.NaN));
            Assert.IsFalse(PatchChecks.IsDefaultFrameTick(BitConverter.ToSingle(new byte[] { 0x01, 0x00, 0x00, 0x00 }, 0)));
        }

        [TestMethod]
        public void PatchedFrameTick()
        {
            Assert.IsTrue(PatchChecks.IsPatchedFrameTick(1f / 30f));
            Assert.IsTrue(PatchChecks.IsPatchedFrameTick(1f / 360f));
            Assert.IsFalse(PatchChecks.IsPatchedFrameTick(1f / 10f));
            Assert.IsFalse(PatchChecks.IsPatchedFrameTick(0f));
        }

        [TestMethod]
        public void PlausibleTimescale()
        {
            Assert.IsTrue(PatchChecks.IsPlausibleTimescale(1.0f));
            Assert.IsTrue(PatchChecks.IsPlausibleTimescale(0.0001f)); // what the tool writes for 0 %
            Assert.IsTrue(PatchChecks.IsPlausibleTimescale(9.99f));
            Assert.IsFalse(PatchChecks.IsPlausibleTimescale(0f));
            Assert.IsFalse(PatchChecks.IsPlausibleTimescale(-1f));
            Assert.IsFalse(PatchChecks.IsPlausibleTimescale(1234.5f));
            Assert.IsFalse(PatchChecks.IsPlausibleTimescale(float.NaN));
        }

        [TestMethod]
        public void MovImmDisp8()
        {
            Assert.IsTrue(PatchChecks.IsMovImmDisp8(0x43));  // [rbx+disp8]
            Assert.IsFalse(PatchChecks.IsMovImmDisp8(0x83)); // [rbx+disp32]
            Assert.IsFalse(PatchChecks.IsMovImmDisp8(0x44)); // SIB byte follows
            Assert.IsFalse(PatchChecks.IsMovImmDisp8(0x03)); // no displacement
            Assert.IsFalse(PatchChecks.IsMovImmDisp8(0x4B)); // reg field isn't /0
        }
    }

    [TestClass]
    public class AttachPolicyTests
    {
        [TestMethod]
        public void BlocksGameWithEac()
        {
            Assert.IsTrue(AttachPolicy.EacBlocksAttach(true, false, false));
        }

        [TestMethod]
        public void AllowsGamesWithoutEac()
        {
            Assert.IsFalse(AttachPolicy.EacBlocksAttach(false, false, false));
            Assert.IsFalse(AttachPolicy.EacBlocksAttach(true, true, false));  // Seamless Co-op
            Assert.IsFalse(AttachPolicy.EacBlocksAttach(true, false, true));  // started by the tool
        }

        [TestMethod]
        public void ReopenedToolDoesNotAskToRestartItsOwnGame()
        {
            // steam_appid.txt is gone, but an earlier run attached to this process: offlineGame is true
            Assert.IsFalse(AttachPolicy.NeedsRestart(false, false, false, true));
            Assert.IsTrue(AttachPolicy.NeedsRestart(false, false, false, false)); // unknown game
            Assert.IsTrue(AttachPolicy.NeedsRestart(false, false, true, true));   // EAC always asks
            Assert.IsFalse(AttachPolicy.NeedsRestart(true, true, false, false));  // Seamless Co-op
        }

        [TestMethod]
        public void SeamlessRequestedForOfflineGameNeedsRestart()
        {
            Assert.IsTrue(AttachPolicy.IsWrongMode(true, false, false, true));
            Assert.IsTrue(AttachPolicy.NeedsRestart(true, false, false, true));
            Assert.IsFalse(AttachPolicy.IsWrongMode(true, true, false, true));
            Assert.IsFalse(AttachPolicy.IsWrongMode(false, false, false, true));
        }

        [TestMethod]
        public void LaunchedProcessMatchesById()
        {
            DateTime launched = new DateTime(2026, 12, 10, 20, 0, 0);
            Assert.IsTrue(AttachPolicy.IsLaunchedProcess(4242, launched.AddSeconds(1), 4242, launched));
            // a game started much later through Steam, after the tool's own game was closed
            Assert.IsFalse(AttachPolicy.IsLaunchedProcess(5151, launched.AddMinutes(20), 4242, launched));
            Assert.IsFalse(AttachPolicy.IsLaunchedProcess(5151, launched.AddSeconds(1), 4242, launched));
        }

        [TestMethod]
        public void LaunchedProcessWithoutIdNeedsRecentStart()
        {
            DateTime launched = new DateTime(2026, 12, 10, 20, 0, 0);
            Assert.IsTrue(AttachPolicy.IsLaunchedProcess(4242, launched.AddSeconds(5), -1, launched));
            Assert.IsFalse(AttachPolicy.IsLaunchedProcess(4242, launched.AddMinutes(20), -1, launched));
            Assert.IsFalse(AttachPolicy.IsLaunchedProcess(4242, launched.AddMinutes(-5), -1, launched));
            Assert.IsFalse(AttachPolicy.IsLaunchedProcess(4242, launched, 4242, DateTime.MinValue));
        }
    }

    [TestClass]
    public class PatchStateTests
    {
        [TestMethod]
        public void RoundTrip()
        {
            PatchState state = new PatchState { ProcessId = 1234, ProcessStartTicks = 638700000000000000, ModuleBase = 0x7FF700000000, ModuleSize = 0x5000000 };
            state.Patches["deathpenalty"] = new KeyValuePair<long, byte[]>(0x7FF700123456, new byte[] { 0xE8, 0xAA, 0xB6, 0x05, 0x00 });
            state.Caves["fov"] = new PatchState.CaveEntry { InstructionAddress = 0x7FF700200000, CaveAddress = 0x7FF6F0000000, DataCaveAddress = 0x7FF6F0010000, OriginalInstruction = new byte[] { 0x80, 0xBB, 0x88, 0x04, 0x00, 0x00, 0x00 } };

            PatchState parsed = PatchState.Parse(state.Serialize());
            Assert.IsNotNull(parsed);
            Assert.IsTrue(parsed.Matches(1234, 638700000000000000, 0x7FF700000000));
            Assert.AreEqual(0x5000000L, parsed.ModuleSize);
            Assert.AreEqual(0x7FF700123456, parsed.Patches["deathpenalty"].Key);
            CollectionAssert.AreEqual(state.Patches["deathpenalty"].Value, parsed.Patches["deathpenalty"].Value);
            Assert.AreEqual(0x7FF6F0010000, parsed.Caves["fov"].DataCaveAddress);
            CollectionAssert.AreEqual(state.Caves["fov"].OriginalInstruction, parsed.Caves["fov"].OriginalInstruction);
        }

        [TestMethod]
        public void RejectsBadInput()
        {
            Assert.IsNull(PatchState.Parse(null));
            Assert.IsNull(PatchState.Parse("v2\nprocess=1;2;3;4"));
            Assert.IsNull(PatchState.Parse("v1\npatch=x;10;ZZ"));
            Assert.IsNull(PatchState.Parse("v1\nprocess=1;2;3"));
        }

        [TestMethod]
        public void ModuleBounds()
        {
            PatchState state = new PatchState { ModuleBase = 0x1000, ModuleSize = 0x100 };
            Assert.IsTrue(state.IsInModule(0x1000, 4));
            Assert.IsTrue(state.IsInModule(0x10FC, 4));
            Assert.IsFalse(state.IsInModule(0x10FD, 4));
            Assert.IsFalse(state.IsInModule(0x0FFF, 1));
        }
    }
}
