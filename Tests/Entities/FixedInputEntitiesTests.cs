using System.Text.RegularExpressions;
using MyGameDevTools.FixedInput.Entities;
using NUnit.Framework;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using UnityEngine;
using UnityEngine.TestTools;

namespace MyGameDevTools.FixedInput.Tests
{
    /// <summary>Only the ECS-specific parts.</summary>
    public class FixedInputEntitiesTests
    {
        /// <summary>
        /// An intent sitting behind padding and a nested struct, because a scan that only handles
        /// an intent at offset zero would pass a simpler fixture and still be wrong.
        /// </summary>
        struct DemoInput : IComponentData
        {
            public byte Leading;
            public Nested Inner;
            public FixedInputEvent Attack;

            public struct Nested
            {
                public int Filler;
                public FixedInputEvent Buried;
            }
        }

        World _world;

        [SetUp]
        public void SetUp()
        {
            FixedInputDiagnostics.ResetState();
            _world = new World("FixedInputTests");
        }

        [TearDown]
        public void TearDown()
        {
            if (_world is { IsCreated: true })
                _world.Dispose();

            FixedInputDiagnostics.ResetState();
        }

        FixedStepSimulationSystemGroup CreateFixedGroup()
        {
            FixedStepSimulationSystemGroup group = _world.GetOrCreateSystemManaged<FixedStepSimulationSystemGroup>();
            group.AddSystemToUpdateList(_world.GetOrCreateSystem<FixedTickInitializationSystem>());
            group.AddSystemToUpdateList(_world.GetOrCreateSystem<FixedTickEntitiesSystem>());
            group.AddSystemToUpdateList(_world.GetOrCreateSystem<FixedInputEventEntitiesDiagnostics>());
            group.SortSystems();
            return group;
        }

        /// <summary>
        /// Runs exactly group updates, with the rate manager taken out so the count is
        /// deterministic rather than a function of wall-clock time.
        /// </summary>
        void Step(FixedStepSimulationSystemGroup group, int steps)
        {
            group.RateManager = null;

            for (int i = 0; i < steps; i++)
                group.Update();
        }

        [Test]
        public void TheIntentIsUnmanaged_SoItCanBeAComponentField()
        {
            Assert.IsTrue(UnsafeUtility.IsUnmanaged<FixedInputEvent>());
            Assert.IsTrue(UnsafeUtility.IsUnmanaged<DemoInput>());
        }

        [Test]
        public void TheTickSingletonIsCreatedAndAdvancesOncePerGroupUpdate()
        {
            FixedStepSimulationSystemGroup group = CreateFixedGroup();

            Step(group, 1);
            Assert.IsTrue(_world.EntityManager.CreateEntityQuery(typeof(FixedTickSingleton)).CalculateEntityCount() == 1,
                "The initialization system must create the singleton before anything reads it.");

            uint start = _world.EntityManager.CreateEntityQuery(typeof(FixedTickSingleton)).GetSingleton<FixedTickSingleton>().Value;

            Step(group, 5);

            uint end = _world.EntityManager.CreateEntityQuery(typeof(FixedTickSingleton)).GetSingleton<FixedTickSingleton>().Value;
            Assert.AreEqual(start + 5, end);
        }

        [Test]
        public void EntitiesTickSourceReportsTheSingletonThroughTheInterface()
        {
            FixedStepSimulationSystemGroup group = CreateFixedGroup();
            Step(group, 4);

            ITickSource source = new EntitiesTickSource(_world);
            uint expected = _world.EntityManager.CreateEntityQuery(typeof(FixedTickSingleton)).GetSingleton<FixedTickSingleton>().Value;

            Assert.AreEqual(expected, source.Tick);
        }

        delegate void EditInput(ref DemoInput input, uint tick);

        uint CurrentTick => _world.EntityManager.CreateEntityQuery(typeof(FixedTickSingleton)).GetSingleton<FixedTickSingleton>().Value;

        /// <summary>Changes an entity's input between steps, stamped with the tick the next step will check.</summary>
        void Edit(Entity entity, EditInput edit)
        {
            DemoInput input = _world.EntityManager.GetComponentData<DemoInput>(entity);
            edit(ref input, CurrentTick);
            _world.EntityManager.SetComponentData(entity, input);
        }

        /// <summary>A press nobody reads, stepped until its window has lapsed and the check has seen it.</summary>
        void ExpireAttack(FixedStepSimulationSystemGroup group, Entity entity)
        {
            Edit(entity, (ref DemoInput input, uint tick) => input.Attack.Set(tick));
            Step(group, 2);
        }

        /// <summary>A group that has run once, so the tick singleton exists, and an entity to press on.</summary>
        Entity CreateInputEntity(out FixedStepSimulationSystemGroup group)
        {
            group = CreateFixedGroup();
            Step(group, 1);
            return _world.EntityManager.CreateEntity(typeof(DemoInput));
        }

        [Test]
        public void TheScanFindsAnIntentBehindPaddingAndInsideANestedStruct()
        {
            // The whole reason these tests exist.
            Entity entity = CreateInputEntity(out FixedStepSimulationSystemGroup group);

            Edit(entity, (ref DemoInput input, uint tick) =>
            {
                input.Leading = 0xFF;
                input.Inner.Filler = int.MaxValue;
            });

            LogAssert.Expect(LogType.Warning, new Regex(@"DemoInput\.Buried.*none was ever consumed"));

            for (int press = 0; press < 3; press++)
            {
                Edit(entity, (ref DemoInput input, uint tick) => input.Inner.Buried.Set(tick));
                Step(group, 2);
            }
        }

        [Test]
        public void AnEntityFieldNobodyReads_IsReportedOnItsThirdExpiredPress()
        {
            Entity entity = CreateInputEntity(out FixedStepSimulationSystemGroup group);

            ExpireAttack(group, entity);
            ExpireAttack(group, entity);

            // A state machine may ignore the first press or two on purpose, so nothing yet.
            LogAssert.NoUnexpectedReceived();

            LogAssert.Expect(LogType.Warning, new Regex(@"DemoInput\.Attack.*3 presses expired and none was ever consumed"));
            ExpireAttack(group, entity);

            // Once per field, not once per later press.
            for (int press = 0; press < 5; press++)
                ExpireAttack(group, entity);

            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void AConsumedEntityIntentIsNotReported()
        {
            Entity entity = CreateInputEntity(out FixedStepSimulationSystemGroup group);

            for (int press = 0; press < 3; press++)
            {
                Edit(entity, (ref DemoInput input, uint tick) =>
                {
                    input.Attack.Set(tick);
                    input.Attack.TryConsume(tick);
                    input.Inner.Buried.Set(tick);
                    input.Inner.Buried.TryConsume(tick);
                });

                Step(group, 2);
            }

            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void AnEntityFieldConsumedOnce_StaysSilentWhenLaterPressesExpire()
        {
            Entity entity = CreateInputEntity(out FixedStepSimulationSystemGroup group);

            Edit(entity, (ref DemoInput input, uint tick) =>
            {
                input.Attack.Set(tick);
                input.Attack.TryConsume(tick);
            });
            Step(group, 1);

            for (int press = 0; press < 5; press++)
                ExpireAttack(group, entity);

            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void OnePressCountsOnce_HoweverLongItStaysExpired()
        {
            Entity entity = CreateInputEntity(out FixedStepSimulationSystemGroup group);

            Edit(entity, (ref DemoInput input, uint tick) => input.Attack.Set(tick));
            Step(group, 20);

            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void ANewEntityStartsWithAFreshHistory()
        {
            Entity first = CreateInputEntity(out FixedStepSimulationSystemGroup group);

            ExpireAttack(group, first);
            ExpireAttack(group, first);

            _world.EntityManager.DestroyEntity(first);
            Step(group, 1);

            // Entities recycles the index with a new version, which must not inherit the count.
            Entity second = _world.EntityManager.CreateEntity(typeof(DemoInput));
            ExpireAttack(group, second);
            ExpireAttack(group, second);

            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void TheEntitiesDiagnosticNeedsNoRegistration()
        {
            // The managed path needs Register in OnEnable.
            Entity entity = CreateInputEntity(out FixedStepSimulationSystemGroup group);

            LogAssert.Expect(LogType.Warning, new Regex(@"DemoInput\.Attack"));

            for (int press = 0; press < 3; press++)
                ExpireAttack(group, entity);
        }

        [Test]
        public void DisablingDiagnosticsSilencesTheEntitiesPathToo()
        {
            FixedInputDiagnostics.Enabled = false;

            Entity entity = CreateInputEntity(out FixedStepSimulationSystemGroup group);

            for (int press = 0; press < 5; press++)
                ExpireAttack(group, entity);

            LogAssert.NoUnexpectedReceived();
        }
    }
}
