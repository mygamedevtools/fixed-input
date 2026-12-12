using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace MyGameDevTools.FixedInput.Tests
{
    /// <summary>
    /// The diagnostics exist so that a wrong writer order announces itself instead of producing a
    /// character that silently ignores input, so what they do and do not report is the behavior.
    /// </summary>
    public class FixedInputDiagnosticsTests
    {
        class Surface
        {
            public FixedInputEvent Attack;

            [FixedInputWindow(5)]
            public FixedInputEvent Combo;
        }

        Surface _surface;

        [SetUp]
        public void SetUp()
        {
            FixedInputDiagnostics.ResetState();
            _surface = new Surface();
            FixedInputDiagnostics.Register(_surface);
        }

        [TearDown]
        public void TearDown()
        {
            FixedInputDiagnostics.Unregister(_surface);
            FixedInputDiagnostics.ResetState();
        }

        /// <summary>A press set during its step, read by nobody, and checked once its window has lapsed.</summary>
        void ExpireAttack(uint tick)
        {
            _surface.Attack.Set(tick);
            FixedInputDiagnostics.CheckForUnconsumed(tick);
            FixedInputDiagnostics.CheckForUnconsumed(tick + 1);
        }

        /// <summary>Used by one test only, so no other test has its window cached already.</summary>
        class DefaultWindowSurface
        {
            public FixedInputEvent Dodge;
        }

        [Test]
        public void ADefaultWindow_DoesNotOutliveAReset()
        {
            DefaultWindowSurface surface = new DefaultWindowSurface();

            FixedInputDiagnostics.DefaultWindow = 100;
            FixedInputDiagnostics.Register(surface);
            FixedInputDiagnostics.CheckForUnconsumed(1);

            FixedInputDiagnostics.ResetState();
            FixedInputDiagnostics.Register(surface);

            LogAssert.Expect(LogType.Warning, new Regex("'Dodge'.*window 0"));

            for (uint tick = 200; tick < 200 + FixedInputDiagnostics.UnconsumedThreshold * 10; tick += 10)
            {
                surface.Dodge.Set(tick);
                FixedInputDiagnostics.CheckForUnconsumed(tick + 1);
            }

            FixedInputDiagnostics.Unregister(surface);
        }

        [Test]
        public void AFieldNobodyReads_IsReportedOnItsThirdExpiredPress()
        {
            ExpireAttack(100);
            ExpireAttack(110);

            // A stateful reader may ignore the first press or two on purpose, so nothing yet.
            LogAssert.NoUnexpectedReceived();

            LogAssert.Expect(LogType.Warning, new Regex("'Attack'.*3 presses expired and none was ever consumed.*set at tick 120"));
            ExpireAttack(120);
        }

        [Test]
        public void AConsumedIntent_IsNotReported()
        {
            for (uint tick = 100; tick <= 120; tick += 10)
            {
                _surface.Attack.Set(tick);
                Assert.IsTrue(_surface.Attack.TryConsume(tick));

                FixedInputDiagnostics.CheckForUnconsumed(tick);
                FixedInputDiagnostics.CheckForUnconsumed(tick + 1);
            }

            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void AFieldConsumedOnce_StaysSilentWhenLaterPressesExpire()
        {
            // An Update-phase writer binds to the next step, so the check sees the press armed
            // before the reader takes it.
            _surface.Attack.Set(101);
            FixedInputDiagnostics.CheckForUnconsumed(100);
            Assert.IsTrue(_surface.Attack.TryConsume(101));
            FixedInputDiagnostics.CheckForUnconsumed(101);

            // What a state machine does with Attack while airborne: something reads the field, it
            // just chose not to.
            for (uint tick = 110; tick <= 150; tick += 10)
                ExpireAttack(tick);

            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void APressSetAndConsumedWithinOneStep_CountsAsTaken()
        {
            // A FixedUpdate writer ahead of its reader: the check never sees this press armed.
            _surface.Attack.Set(100);
            Assert.IsTrue(_surface.Attack.TryConsume(100));
            FixedInputDiagnostics.CheckForUnconsumed(100);

            for (uint tick = 110; tick <= 150; tick += 10)
                ExpireAttack(tick);

            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void Clear_CountsAsTaken()
        {
            _surface.Attack.Set(100);
            FixedInputDiagnostics.CheckForUnconsumed(100);
            _surface.Attack.Clear();
            FixedInputDiagnostics.CheckForUnconsumed(101);

            for (uint tick = 110; tick <= 150; tick += 10)
                ExpireAttack(tick);

            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void ADeclaredWindow_DelaysEachExpiryUntilThePressIsActuallyLost()
        {
            for (uint set = 100; set <= 120; set += 10)
            {
                _surface.Combo.Set(set);

                for (uint tick = set; tick <= set + 5; tick++)
                    FixedInputDiagnostics.CheckForUnconsumed(tick);

                if (set == 120)
                {
                    // Two presses lost and the third still inside its window.
                    LogAssert.NoUnexpectedReceived();
                    LogAssert.Expect(LogType.Warning, new Regex("'Combo'.*3 presses expired.*window 5"));
                }

                FixedInputDiagnostics.CheckForUnconsumed(set + 6);
            }
        }

        [Test]
        public void AnIntentBoundToAFutureStep_IsNotCounted()
        {
            ExpireAttack(100);
            ExpireAttack(110);

            // What an Update-phase writer produces between the increment and the next step.
            _surface.Attack.Set(121);
            FixedInputDiagnostics.CheckForUnconsumed(120);

            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void OnePressCountsOnce_HoweverLongItStaysExpired()
        {
            _surface.Attack.Set(100);

            for (uint tick = 100; tick <= 200; tick++)
                FixedInputDiagnostics.CheckForUnconsumed(tick);

            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void AFieldIsReportedOnce_NotOncePerLaterPress()
        {
            LogAssert.Expect(LogType.Warning, new Regex("'Attack'"));

            // Would be a line per press for the rest of the session without the suppression.
            for (uint tick = 100; tick <= 200; tick += 10)
                ExpireAttack(tick);

            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void RegisteringAgain_ForgetsEarlierExpiredPresses()
        {
            ExpireAttack(100);
            ExpireAttack(110);

            FixedInputDiagnostics.Unregister(_surface);
            FixedInputDiagnostics.Register(_surface);

            ExpireAttack(120);
            ExpireAttack(130);
            LogAssert.NoUnexpectedReceived();

            LogAssert.Expect(LogType.Warning, new Regex("'Attack'.*set at tick 140"));
            ExpireAttack(140);
        }

        [Test]
        public void RegisteringAgain_ForgetsThatAPressWasTaken()
        {
            _surface.Attack.Set(100);
            Assert.IsTrue(_surface.Attack.TryConsume(100));
            FixedInputDiagnostics.CheckForUnconsumed(100);

            FixedInputDiagnostics.Unregister(_surface);
            FixedInputDiagnostics.Register(_surface);

            LogAssert.Expect(LogType.Warning, new Regex("'Attack'.*3 presses expired"));

            for (uint tick = 110; tick <= 130; tick += 10)
                ExpireAttack(tick);
        }

        [Test]
        public void TwoDifferentWritersInOneStep_AreReportedWithBothCallSites()
        {
            FixedInputDiagnostics.NoteSet(_surface, nameof(Surface.Attack), 100);

            LogAssert.Expect(LogType.Error, new Regex("set twice during tick 100, by two different writers"));
            WriteFromSomewhereElse();

            void WriteFromSomewhereElse() => FixedInputDiagnostics.NoteSet(_surface, nameof(Surface.Attack), 100);
        }

        [Test]
        public void TwoWritesFromOneSiteInOneStep_ReadAsAnOverwrittenPress()
        {
            // What a writer in Update does when the frame rate outruns the fixed rate.
            for (int i = 0; i < 2; i++)
                FixedInputDiagnostics.NoteSet(_surface, nameof(Surface.Attack), 100);

            LogAssert.Expect(LogType.Warning, new Regex("set twice during tick 100 from the same place"));
        }

        [Test]
        public void OneWritePerStep_IsNotReported()
        {
            for (uint tick = 100; tick < 110; tick++)
                FixedInputDiagnostics.NoteSet(_surface, nameof(Surface.Attack), tick);
        }

        [Test]
        public void Disabled_ReportsNothing()
        {
            FixedInputDiagnostics.Enabled = false;

            for (uint tick = 100; tick <= 200; tick += 10)
                ExpireAttack(tick);

            FixedInputDiagnostics.NoteSet(_surface, nameof(Surface.Attack), 100);
            FixedInputDiagnostics.NoteSet(_surface, nameof(Surface.Attack), 100);

            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void AnUnregisteredSurface_IsNoLongerWatched()
        {
            FixedInputDiagnostics.Unregister(_surface);

            for (uint tick = 100; tick <= 200; tick += 10)
                ExpireAttack(tick);

            LogAssert.NoUnexpectedReceived();
        }
    }
}
