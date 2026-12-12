using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Unity.Scripting.LifecycleManagement;
using Debug = UnityEngine.Debug;
using UnityEngine;

namespace MyGameDevTools.FixedInput
{
    /// <summary>Turns the two silent failures of an input surface into messages that name the field.</summary>
    public static class FixedInputDiagnostics
    {
        /// <summary>Whether the checks run.</summary>
        [NoAutoStaticsCleanup]
        public static bool Enabled { get; set; } =
#if UNITY_EDITOR || UNITY_ENABLE_CHECKS
            true;
#else
            false;
#endif

        /// <summary>The window assumed for a field with no FixedInputWindow attribute.</summary>
        [NoAutoStaticsCleanup]
        public static uint DefaultWindow { get; set; }

#if UNITY_EDITOR || UNITY_ENABLE_CHECKS
        // ResetState clears these on entering play mode, except _fieldsByType, which holds nothing from
        // a session.
        [NoAutoStaticsCleanup] static readonly List<WeakReference<object>> _surfaces = new List<WeakReference<object>>();
        [NoAutoStaticsCleanup] static readonly Dictionary<Type, FieldInfo[]> _fieldsByType = new Dictionary<Type, FieldInfo[]>();
        [NoAutoStaticsCleanup] static readonly Dictionary<FieldInfo, uint> _windowByField = new Dictionary<FieldInfo, uint>();
        [NoAutoStaticsCleanup] static readonly Dictionary<WriterKey, WriteRecord> _writes = new Dictionary<WriterKey, WriteRecord>();
        [NoAutoStaticsCleanup] static readonly HashSet<WriterKey> _reportedDoubleWrite = new HashSet<WriterKey>();
        [NoAutoStaticsCleanup] static readonly Dictionary<WriterKey, FieldHistory> _history = new Dictionary<WriterKey, FieldHistory>();

        // Expired presses a field may collect, with none ever taken, before it is reported. One is
        // not enough: a stateful reader ignores a press on purpose in a state that does not listen,
        // and the first press can land there.
        internal const int UnconsumedThreshold = 3;
#endif

        /// <summary>Watches an input surface for fields whose presses nobody ever consumes.</summary>
        [Conditional("UNITY_EDITOR"), Conditional("UNITY_ENABLE_CHECKS")]
        public static void Register(object surface)
        {
#if UNITY_EDITOR || UNITY_ENABLE_CHECKS
            if (surface == null)
                return;

            // A registration starts from what the fields hold now, so a press set and taken before
            // the first check still reads as taken, and nothing from an earlier registration counts.
            foreach (FieldInfo field in FieldsOf(surface.GetType()))
                _history[new WriterKey(surface, field.Name)] = FieldHistory.Observe((FixedInputEvent)field.GetValue(surface));

            foreach (WeakReference<object> known in _surfaces)
            {
                if (known.TryGetTarget(out object target) && ReferenceEquals(target, surface))
                    return;
            }

            _surfaces.Add(new WeakReference<object>(surface));
#endif
        }

        /// <summary>Stops watching an input surface.</summary>
        [Conditional("UNITY_EDITOR"), Conditional("UNITY_ENABLE_CHECKS")]
        public static void Unregister(object surface)
        {
#if UNITY_EDITOR || UNITY_ENABLE_CHECKS
            for (int i = _surfaces.Count - 1; i >= 0; i--)
            {
                if (!_surfaces[i].TryGetTarget(out object target) || ReferenceEquals(target, surface))
                    _surfaces.RemoveAt(i);
            }

            if (surface != null)
                ForgetHistory(surface);
#endif
        }

        /// <summary>Records that a writer set an intent, so a second writer in the same step can be named.</summary>
        [Conditional("UNITY_EDITOR"), Conditional("UNITY_ENABLE_CHECKS")]
        public static void NoteSet(
            object surface,
            string field,
            uint tick,
            [CallerFilePath] string callerFile = "",
            [CallerLineNumber] int callerLine = 0)
        {
#if UNITY_EDITOR || UNITY_ENABLE_CHECKS
            if (!Enabled || surface == null)
                return;

            WriterKey key = new WriterKey(surface, field);
            string site = $"{callerFile}:{callerLine}";

            if (_writes.TryGetValue(key, out WriteRecord previous) && previous.Tick == tick && _reportedDoubleWrite.Add(key))
            {

                if (previous.Site != site)
                {
                    Debug.LogError(
                        $"[FixedInput] '{field}' on {Describe(surface)} was set twice during tick {tick}, by two different writers:\n" +
                        $"  {previous.Site}\n  {site}\n" +
                        "Exactly one writer may fill an input surface per frame. The usual cause is a scripted writer " +
                        "driving a character whose device writer is still enabled, so one of the two presses is lost.",
                        surface as UnityEngine.Object);
                }
                else
                {
                    Debug.LogWarning(
                        $"[FixedInput] '{field}' on {Describe(surface)} was set twice during tick {tick} from the same place ({site}), " +
                        "so the first press was overwritten before anything could consume it. A writer running in Update " +
                        "does this whenever the frame rate outruns the fixed rate; move it to FixedUpdate if every press must count.",
                        surface as UnityEngine.Object);
                }
            }

            _writes[key] = new WriteRecord(tick, site);
#endif
        }

        /// <summary>
        /// Reports every registered field whose presses keep expiring while none has ever been
        /// consumed. Runs at the start of a step, looking back at the step that just finished.
        /// </summary>
        [Conditional("UNITY_EDITOR"), Conditional("UNITY_ENABLE_CHECKS")]
        public static void CheckForUnconsumed(uint tick)
        {
#if UNITY_EDITOR || UNITY_ENABLE_CHECKS
            if (!Enabled)
                return;

            for (int i = _surfaces.Count - 1; i >= 0; i--)
            {
                if (!_surfaces[i].TryGetTarget(out object surface) || surface is UnityEngine.Object dead && dead == null)
                {
                    if (surface != null)
                        ForgetHistory(surface);

                    _surfaces.RemoveAt(i);
                    continue;
                }

                foreach (FieldInfo field in FieldsOf(surface.GetType()))
                {
                    FixedInputEvent value = (FixedInputEvent)field.GetValue(surface);

                    WriterKey key = new WriterKey(surface, field.Name);

                    if (!_history.TryGetValue(key, out FieldHistory history))
                        history = FieldHistory.Observe(value);

                    uint window = WindowOf(field);

                    if (history.Track(value, tick, window))
                    {
                        Debug.LogWarning(
                            $"[FixedInput] '{field.Name}' on {Describe(surface)}: {history.ExpiredPresses} presses expired and none was ever consumed " +
                            $"(the last set at tick {value.SetTick}, now tick {tick}, window {window}).\n" +
                            "Either nothing reads this field, or its reader runs before its writer in the same step. " +
                            "A writer in FixedUpdate must execute before its readers.",
                            surface as UnityEngine.Object);
                    }

                    _history[key] = history;
                }
            }
#endif
        }

#if UNITY_EDITOR || UNITY_ENABLE_CHECKS
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void OnEnteringPlayMode() => ResetState();

        /// <summary>Forgets every watched surface, recorded write, field history and suppressed report.</summary>
        internal static void ResetState()
        {
            _surfaces.Clear();
            _writes.Clear();
            _reportedDoubleWrite.Clear();
            _history.Clear();

            // Holds the default window for fields without an attribute, so it goes with the default.
            _windowByField.Clear();
            DefaultWindow = 0;
            Enabled = true;
        }

        static void ForgetHistory(object surface)
        {
            foreach (FieldInfo field in FieldsOf(surface.GetType()))
                _history.Remove(new WriterKey(surface, field.Name));
        }

        static FieldInfo[] FieldsOf(Type type)
        {
            if (_fieldsByType.TryGetValue(type, out FieldInfo[] cached))
                return cached;

            List<FieldInfo> found = new List<FieldInfo>();

            for (Type current = type; current != null && current != typeof(object); current = current.BaseType)
            {
                foreach (FieldInfo field in current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (field.FieldType == typeof(FixedInputEvent))
                        found.Add(field);
                }
            }

            cached = found.ToArray();
            _fieldsByType[type] = cached;
            return cached;
        }

        static uint WindowOf(FieldInfo field)
        {
            if (_windowByField.TryGetValue(field, out uint cached))
                return cached;

            cached = field.GetCustomAttribute<FixedInputWindowAttribute>()?.Window ?? DefaultWindow;
            _windowByField[field] = cached;
            return cached;
        }

        static string Describe(object surface)
        {
            if (surface is Component component && component != null)
                return $"{component.GetType().Name} on '{component.gameObject.name}'";

            return surface.GetType().Name;
        }

        readonly struct WriterKey : IEquatable<WriterKey>
        {
            readonly object _surface;
            readonly string _field;

            public WriterKey(object surface, string field)
            {
                _surface = surface;
                _field = field;
            }

            public bool Equals(WriterKey other) => ReferenceEquals(_surface, other._surface) && _field == other._field;

            public override bool Equals(object obj) => obj is WriterKey other && Equals(other);

            public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(_surface), _field);
        }

        /// <summary>
        /// What the unconsumed check knows about one watched field: one field of a registered
        /// surface, or one intent of one entity.
        /// </summary>
        internal struct FieldHistory
        {
            // The field as the last check saw it.
            public uint LastSetTick;
            public bool WasArmed;

            // Whether a press was ever consumed or cleared since watching began.
            public bool EverTaken;

            // Expired presses counted while EverTaken is false, and the set tick of the last one.
            public int ExpiredPresses;
            public uint LastExpiredSetTick;

            public static FieldHistory Observe(FixedInputEvent value) =>
                new FieldHistory { LastSetTick = value.SetTick, WasArmed = value.IsArmed };

            /// <summary>
            /// Folds in what this check sees, and returns true exactly once: when the field's
            /// presses have expired often enough, with none ever taken, to be worth reporting.
            /// </summary>
            public bool Track(FixedInputEvent value, uint tick, uint window)
            {
                bool report = !EverTaken && Inspect(value, tick, window);

                LastSetTick = value.SetTick;
                WasArmed = value.IsArmed;
                return report;
            }

            bool Inspect(FixedInputEvent value, uint tick, uint window)
            {
                if (!value.IsArmed)
                {
                    // TryConsume and Clear disarm but keep the set tick. Seen armed last time, or
                    // set again since, means a reader took a press, so something does read this
                    // field and any press it ignores from now on is a choice.
                    if (WasArmed || value.SetTick != LastSetTick)
                        EverTaken = true;

                    return false;
                }

                uint age = unchecked(tick - value.SetTick);

                // A future set tick underflows to an enormous age, which is an Update-phase writer
                // waiting for its step rather than anything lost.
                if (age <= window || age > uint.MaxValue / 2)
                    return false;

                // One press stays armed and expired for many steps, and counts once.
                if (ExpiredPresses > 0 && LastExpiredSetTick == value.SetTick)
                    return false;

                ExpiredPresses++;
                LastExpiredSetTick = value.SetTick;
                return ExpiredPresses == UnconsumedThreshold;
            }
        }

        readonly struct WriteRecord
        {
            public readonly uint Tick;
            public readonly string Site;

            public WriteRecord(uint tick, string site)
            {
                Tick = tick;
                Site = site;
            }
        }
#endif
    }
}
