#if UNITY_EDITOR || UNITY_ENABLE_CHECKS
using System;
using System.Collections.Generic;
using System.Reflection;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using UnityEngine;

namespace MyGameDevTools.FixedInput.Entities
{
    /// <summary>Reports entity intents whose presses nobody ever consumes.</summary>
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup), OrderLast = true)]
    [UpdateBefore(typeof(FixedTickEntitiesSystem))]
    public partial struct FixedInputEventEntitiesDiagnostics : ISystem
    {
        /// <summary>One field inside one component type.</summary>
        struct IntentField
        {
            public ComponentType Component;
            public int Offset;
            public int ComponentSize;
            public uint Window;
            public FixedString128Bytes Description;
        }

        /// <summary>One intent of one entity.</summary>
        struct EntityField : IEquatable<EntityField>
        {
            public Entity Entity;
            public int Field;

            public bool Equals(EntityField other) => Entity == other.Entity && Field == other.Field;

            public override int GetHashCode() => Entity.GetHashCode() * 397 ^ Field;
        }

        NativeList<IntentField> _fields;
        NativeHashMap<EntityField, FixedInputDiagnostics.FieldHistory> _history;
        NativeArray<DynamicComponentTypeHandle> _handles;
        EntityTypeHandle _entityHandle;
        EntityQuery _query;

        public void OnCreate(ref SystemState state)
        {
            List<IntentField> found = ScanTypeManager();

            if (found.Count == 0)
            {
                // No component in the project holds an intent, so there is nothing to watch.
                state.Enabled = false;
                return;
            }

            _fields = new NativeList<IntentField>(found.Count, Allocator.Persistent);

            NativeList<ComponentType> any = new NativeList<ComponentType>(found.Count, Allocator.Temp);

            for (int i = 0; i < found.Count; i++)
            {
                _fields.Add(found[i]);

                // One component can hold several intents, and the query wants each type once.
                if (!any.Contains(found[i].Component))
                    any.Add(found[i].Component);
            }

            _query = new EntityQueryBuilder(Allocator.Temp)
                .WithAny(ref any)
                .WithOptions(EntityQueryOptions.IncludeDisabledEntities)
                .Build(ref state);

            any.Dispose();

            // Created once and refreshed each update; creating them in OnUpdate costs a lookup per
            // frame and Entities warns about it.
            _handles = new NativeArray<DynamicComponentTypeHandle>(_fields.Length, Allocator.Persistent);

            for (int f = 0; f < _fields.Length; f++)
                _handles[f] = state.GetDynamicComponentTypeHandle(_fields[f].Component);

            _entityHandle = state.GetEntityTypeHandle();

            _history = new NativeHashMap<EntityField, FixedInputDiagnostics.FieldHistory>(64, Allocator.Persistent);

            state.RequireForUpdate<FixedTickSingleton>();
        }

        public void OnDestroy(ref SystemState state)
        {
            if (_fields.IsCreated)
                _fields.Dispose();

            if (_handles.IsCreated)
                _handles.Dispose();

            if (_history.IsCreated)
                _history.Dispose();
        }

        public void OnUpdate(ref SystemState state)
        {
            if (!FixedInputDiagnostics.Enabled)
                return;

            uint tick = SystemAPI.GetSingleton<FixedTickSingleton>().Value;

            for (int f = 0; f < _handles.Length; f++)
            {
                DynamicComponentTypeHandle refreshed = _handles[f];
                refreshed.Update(ref state);
                _handles[f] = refreshed;
            }

            _entityHandle.Update(ref state);

            NativeArray<ArchetypeChunk> chunks = _query.ToArchetypeChunkArray(Allocator.Temp);
            int watched = 0;

            foreach (ArchetypeChunk chunk in chunks)
            {
                for (int f = 0; f < _fields.Length; f++)
                {
                    IntentField field = _fields[f];
                    DynamicComponentTypeHandle handle = _handles[f];

                    if (!chunk.Has(ref handle))
                        continue;

                    NativeArray<byte> raw = chunk.GetDynamicComponentDataArrayReinterpret<byte>(ref handle, field.ComponentSize);
                    NativeArray<Entity> entities = chunk.GetNativeArray(_entityHandle);

                    for (int e = 0; e < chunk.Count; e++)
                    {
                        FixedInputEvent value = ReadIntent(raw, e * field.ComponentSize + field.Offset);
                        EntityField key = new EntityField { Entity = entities[e], Field = f };

                        // An entity has no registration, so its history starts the first time the
                        // check sees it, as if from the default value a component is created with.
                        _history.TryGetValue(key, out FixedInputDiagnostics.FieldHistory history);

                        if (history.Track(value, tick, field.Window))
                        {
                            Debug.LogWarning(
                                $"[FixedInput] '{field.Description}' on {entities[e].ToFixedString()}: {history.ExpiredPresses} presses expired " +
                                $"and none was ever consumed (the last set at tick {value.SetTick}, now tick {tick}, window {field.Window}).\n" +
                                "Either no system reads this field, or its reader is ordered before its writer in the same step.");
                        }

                        _history[key] = history;
                        watched++;
                    }
                }
            }

            chunks.Dispose();

            // Every watched intent was visited above, so anything more is a destroyed entity or a
            // removed component.
            if (_history.Count > watched)
                ForgetUnwatched(ref state);
        }

        void ForgetUnwatched(ref SystemState state)
        {
            NativeArray<EntityField> keys = _history.GetKeyArray(Allocator.Temp);

            foreach (EntityField key in keys)
            {
                if (!state.EntityManager.Exists(key.Entity) || !state.EntityManager.HasComponent(key.Entity, _fields[key.Field].Component))
                    _history.Remove(key);
            }

            keys.Dispose();
        }

        static unsafe FixedInputEvent ReadIntent(NativeArray<byte> raw, int byteOffset)
        {
            byte* basePointer = (byte*)NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(raw);
            return UnsafeUtility.ReadArrayElement<FixedInputEvent>(basePointer + byteOffset, 0);
        }

        /// <summary>
        /// Finds every registered component type holding a FixedInputEvent, and where inside it
        /// sits.
        /// </summary>
        static List<IntentField> ScanTypeManager()
        {
            List<IntentField> found = new List<IntentField>();

            foreach (TypeManager.TypeInfo info in TypeManager.GetAllTypes())
            {
                if (info.Category != TypeManager.TypeCategory.ComponentData)
                    continue;

                Type type = info.Type;

                if (type == null || info.SizeInChunk <= 0)
                    continue;

                foreach ((FieldInfo field, int offset) in IntentFieldsOf(type))
                {
                    found.Add(new IntentField
                    {
                        Component = ComponentType.ReadOnly(info.TypeIndex),
                        Offset = offset,
                        ComponentSize = info.SizeInChunk,
                        Window = field.GetCustomAttribute<FixedInputWindowAttribute>()?.Window ?? FixedInputDiagnostics.DefaultWindow,
                        Description = new FixedString128Bytes($"{type.Name}.{field.Name}")
                    });
                }
            }

            return found;
        }

        /// <summary>
        /// Walks a component's fields, including nested structs, returning the byte offset of every
        /// relative to the start of the component.
        /// </summary>
        static IEnumerable<(FieldInfo field, int offset)> IntentFieldsOf(Type type, int baseOffset = 0, int depth = 0)
        {
            // Guards against a cycle that cannot exist in a value type but costs nothing to rule out.
            if (depth > 8)
                yield break;

            foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                int offset = baseOffset + UnsafeUtility.GetFieldOffset(field);

                if (field.FieldType == typeof(FixedInputEvent))
                {
                    yield return (field, offset);
                    continue;
                }

                if (!field.FieldType.IsValueType || field.FieldType.IsPrimitive || field.FieldType.IsEnum)
                    continue;

                foreach ((FieldInfo nested, int nestedOffset) in IntentFieldsOf(field.FieldType, offset, depth + 1))
                    yield return (nested, nestedOffset);
            }
        }
    }
}
#endif
