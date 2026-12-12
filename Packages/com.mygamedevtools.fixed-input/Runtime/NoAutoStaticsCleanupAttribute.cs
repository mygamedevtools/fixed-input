#if !UNITY_6000_5_OR_NEWER
using System;

namespace Unity.Scripting.LifecycleManagement
{
    /// <summary>
    /// Stands in for the engine's attribute, which arrived in 6000.5, so statics can carry it without
    /// a version check on each. Nothing reads it on older versions.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Event)]
    sealed class NoAutoStaticsCleanupAttribute : Attribute { }
}
#endif
