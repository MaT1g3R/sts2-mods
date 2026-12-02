using System;
using System.Collections.Generic;
using System.IO.Hashing;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;
using HarmonyLib;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace FastStartup;

/// <summary>
/// Optimises <see cref="ModelIdSerializationCache.Init"/> by scanning raw in-memory ECMA-335
/// assembly metadata (<see cref="MetadataReader"/>) to locate the ~45 model types that actually
/// declare <see cref="SavedPropertyAttribute"/>, avoiding <see cref="Type.GetProperties(BindingFlags)"/>
/// reflection cache construction on the other ~1,820 model types.
/// Produces identical cached property lists, net IDs, and <see cref="ModelIdSerializationCache.Hash"/>.
/// </summary>
[HarmonyPatch]
internal static class ModelCacheOptimizationPatches
{
    private const BindingFlags DeclaredInstanceFlags =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private const string SavedPropertyAttrName = "SavedPropertyAttribute";
    private const string SavedPropertyAttrNamespace = "MegaCrit.Sts2.Core.Saves.Runs";

    private readonly record struct SavedPropEntry(PropertyInfo Property, int Order, bool IsInheritable);

    private sealed class TypeSavedProps
    {
        public readonly SavedPropEntry[] AllEntries;
        public readonly SavedPropEntry[] InheritableEntries;
        public readonly List<PropertyInfo>? SortedProperties;

        public TypeSavedProps(SavedPropEntry[] allEntries, SavedPropEntry[] inheritableEntries, List<PropertyInfo>? sortedProperties)
        {
            AllEntries = allEntries;
            InheritableEntries = inheritableEntries;
            SortedProperties = sortedProperties;
        }
    }

    private sealed unsafe class AssemblyMetadataIndex
    {
        public readonly bool HasMetadata;
        public readonly byte* Blob;
        public readonly int Length;
        public readonly Dictionary<int, List<string>> DeclaredSavedPropNamesByTypeToken;

        private AssemblyMetadataIndex(bool hasMetadata, byte* blob, int length, Dictionary<int, List<string>> declaredByToken)
        {
            HasMetadata = hasMetadata;
            Blob = blob;
            Length = length;
            DeclaredSavedPropNamesByTypeToken = declaredByToken;
        }

        public static AssemblyMetadataIndex Build(Assembly assembly)
        {
            var declaredByToken = new Dictionary<int, List<string>>();
            if (!assembly.TryGetRawMetadata(out byte* blob, out int length) || blob == null || length <= 0)
            {
                return new AssemblyMetadataIndex(false, null, 0, declaredByToken);
            }

            var reader = new MetadataReader(blob, length);
            var matchingCtors = new HashSet<EntityHandle>();
            var checkedCtors = new Dictionary<EntityHandle, bool>();

            // If SavedPropertyAttribute is defined in this assembly (sts2.dll), find its constructor handles once.
            foreach (TypeDefinitionHandle tdHandle in reader.TypeDefinitions)
            {
                TypeDefinition td = reader.GetTypeDefinition(tdHandle);
                if (reader.StringComparer.Equals(td.Name, SavedPropertyAttrName)
                    && reader.StringComparer.Equals(td.Namespace, SavedPropertyAttrNamespace))
                {
                    foreach (MethodDefinitionHandle mdHandle in td.GetMethods())
                    {
                        MethodDefinition md = reader.GetMethodDefinition(mdHandle);
                        if (reader.StringComparer.Equals(md.Name, ".ctor"))
                        {
                            matchingCtors.Add(mdHandle);
                            checkedCtors[mdHandle] = true;
                        }
                    }
                    break;
                }
            }

            HashSet<PropertyDefinitionHandle>? savedPropHandles = null;
            foreach (CustomAttributeHandle caHandle in reader.CustomAttributes)
            {
                CustomAttribute ca = reader.GetCustomAttribute(caHandle);
                if (ca.Parent.Kind != HandleKind.PropertyDefinition)
                {
                    continue;
                }

                EntityHandle ctor = ca.Constructor;
                if (!checkedCtors.TryGetValue(ctor, out bool isMatch))
                {
                    isMatch = CheckConstructorMatches(reader, ctor, matchingCtors);
                    checkedCtors[ctor] = isMatch;
                }

                if (isMatch)
                {
                    savedPropHandles ??= new HashSet<PropertyDefinitionHandle>();
                    savedPropHandles.Add((PropertyDefinitionHandle)ca.Parent);
                }
            }

            if (savedPropHandles != null && savedPropHandles.Count > 0)
            {
                foreach (TypeDefinitionHandle tdHandle in reader.TypeDefinitions)
                {
                    TypeDefinition td = reader.GetTypeDefinition(tdHandle);
                    List<string>? names = null;
                    foreach (PropertyDefinitionHandle propHandle in td.GetProperties())
                    {
                        if (savedPropHandles.Contains(propHandle))
                        {
                            PropertyDefinition propDef = reader.GetPropertyDefinition(propHandle);
                            names ??= new List<string>(2);
                            names.Add(reader.GetString(propDef.Name));
                        }
                    }

                    if (names != null)
                    {
                        declaredByToken[MetadataTokens.GetToken(tdHandle)] = names;
                    }
                }
            }

            return new AssemblyMetadataIndex(true, blob, length, declaredByToken);
        }

        public List<string>? FindInheritedOverrides(int typeMetadataToken, SavedPropEntry[] inherited)
        {
            if (!HasMetadata || inherited.Length == 0)
            {
                return null;
            }

            EntityHandle handle = MetadataTokens.EntityHandle(typeMetadataToken);
            if (handle.Kind != HandleKind.TypeDefinition)
            {
                return null;
            }

            var reader = new MetadataReader(Blob, Length);
            TypeDefinition td = reader.GetTypeDefinition((TypeDefinitionHandle)handle);
            List<string>? overrides = null;

            foreach (PropertyDefinitionHandle propHandle in td.GetProperties())
            {
                StringHandle nameHandle = reader.GetPropertyDefinition(propHandle).Name;
                for (int i = 0; i < inherited.Length; i++)
                {
                    string inheritedName = inherited[i].Property.Name;
                    if (reader.StringComparer.Equals(nameHandle, inheritedName))
                    {
                        overrides ??= new List<string>(1);
                        overrides.Add(inheritedName);
                        break;
                    }
                }
            }

            return overrides;
        }

        private static bool CheckConstructorMatches(
            MetadataReader reader,
            EntityHandle ctor,
            HashSet<EntityHandle> localMatchingCtors)
        {
            if (ctor.Kind == HandleKind.MethodDefinition)
            {
                return localMatchingCtors.Contains(ctor);
            }

            if (ctor.Kind == HandleKind.MemberReference)
            {
                MemberReference mr = reader.GetMemberReference((MemberReferenceHandle)ctor);
                if (mr.Parent.Kind == HandleKind.TypeReference)
                {
                    TypeReference tr = reader.GetTypeReference((TypeReferenceHandle)mr.Parent);
                    return reader.StringComparer.Equals(tr.Name, SavedPropertyAttrName)
                        && reader.StringComparer.Equals(tr.Namespace, SavedPropertyAttrNamespace);
                }
            }

            return false;
        }
    }

    private static readonly TypeSavedProps EmptyProps =
        new(Array.Empty<SavedPropEntry>(), Array.Empty<SavedPropEntry>(), null);

    private static readonly FieldInfo? SavedPropertyCacheField =
        AccessTools.Field(typeof(ModelIdSerializationCache), "_savedPropertyCache");

    private static readonly FieldInfo? PropertyNameToNetIdMapField =
        AccessTools.Field(typeof(ModelIdSerializationCache), "_propertyNameToNetIdMap");

    private static readonly FieldInfo? NetIdToPropertyNameMapField =
        AccessTools.Field(typeof(ModelIdSerializationCache), "_netIdToPropertyNameMap");

    private static readonly Dictionary<Type, TypeSavedProps> HierarchyCache = new(2048);
    private static readonly Dictionary<Assembly, AssemblyMetadataIndex> AssemblyIndexes = new(8);

    internal static void Reset()
    {
        HierarchyCache.Clear();
        AssemblyIndexes.Clear();
    }

    [HarmonyPrefix]
    [HarmonyPriority(Priority.Low)]
    [HarmonyPatch(
        typeof(ModelIdSerializationCache),
        "CachePropertiesForType",
        new[] { typeof(Type), typeof(XxHash32), typeof(byte[]) })]
    private static bool FastCachePropertiesForType(Type type, XxHash32? hasher, byte[]? byteBuffer)
    {
        if (SavedPropertyCacheField?.GetValue(null) is not Dictionary<Type, List<PropertyInfo>> savedPropertyCache
            || PropertyNameToNetIdMapField?.GetValue(null) is not Dictionary<string, int> propertyNameToNetIdMap
            || NetIdToPropertyNameMapField?.GetValue(null) is not List<string> netIdToPropertyNameMap)
        {
            return true;
        }

        TypeSavedProps resolved = GetOrCompute(type);
        List<PropertyInfo>? list = resolved.SortedProperties;
        if (list == null || list.Count == 0)
        {
            return false;
        }

        savedPropertyCache[type] = list;

        for (int i = 0; i < list.Count; i++)
        {
            string name = list[i].Name;
            if (!propertyNameToNetIdMap.ContainsKey(name))
            {
                int count = netIdToPropertyNameMap.Count;
                propertyNameToNetIdMap[name] = count;
                netIdToPropertyNameMap.Add(name);
                if (hasher != null && byteBuffer != null)
                {
                    int bytes = Encoding.UTF8.GetBytes(name, 0, name.Length, byteBuffer, 0);
                    hasher.Append(byteBuffer.AsSpan(0, bytes));
                }
            }
        }

        return false;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(ModelIdSerializationCache), nameof(ModelIdSerializationCache.Init), new Type[0])]
    private static void ClearTempCacheAfterInit()
    {
        HierarchyCache.Clear();
        AssemblyIndexes.Clear();
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(ModelIdSerializationCache), nameof(ModelIdSerializationCache.ResetForTest), new Type[0])]
    private static void ClearTempCacheOnReset()
    {
        HierarchyCache.Clear();
        AssemblyIndexes.Clear();
    }

    private static AssemblyMetadataIndex GetOrBuildAssemblyIndex(Assembly assembly)
    {
        if (AssemblyIndexes.TryGetValue(assembly, out AssemblyMetadataIndex? index))
        {
            return index;
        }

        index = AssemblyMetadataIndex.Build(assembly);
        AssemblyIndexes[assembly] = index;
        return index;
    }

    private static TypeSavedProps GetOrCompute(Type? type)
    {
        if (type == null || type == typeof(object))
        {
            return EmptyProps;
        }

        if (HierarchyCache.TryGetValue(type, out TypeSavedProps? cached))
        {
            return cached;
        }

        TypeSavedProps baseProps = GetOrCompute(type.BaseType);
        SavedPropEntry[] inherited = baseProps.InheritableEntries;

        AssemblyMetadataIndex index = GetOrBuildAssemblyIndex(type.Assembly);
        if (!index.HasMetadata)
        {
            return ComputeViaReflectionFallback(type, baseProps, inherited);
        }

        index.DeclaredSavedPropNamesByTypeToken.TryGetValue(type.MetadataToken, out List<string>? directNames);
        List<string>? overrideNames = inherited.Length > 0
            ? index.FindInheritedOverrides(type.MetadataToken, inherited)
            : null;

        if (directNames == null && overrideNames == null)
        {
            TypeSavedProps passthrough = BuildPassthrough(baseProps, inherited);
            HierarchyCache[type] = passthrough;
            return passthrough;
        }

        var merged = new List<SavedPropEntry>(inherited.Length + (directNames?.Count ?? 0) + (overrideNames?.Count ?? 0));
        var replacedNames = new HashSet<string>(StringComparer.Ordinal);

        if (directNames != null)
        {
            for (int i = 0; i < directNames.Count; i++)
            {
                AddReflectedProperty(type, directNames[i], inheritAttr: false, merged, replacedNames);
            }
        }

        if (overrideNames != null)
        {
            for (int i = 0; i < overrideNames.Count; i++)
            {
                string name = overrideNames[i];
                if (!replacedNames.Contains(name))
                {
                    AddReflectedProperty(type, name, inheritAttr: true, merged, replacedNames);
                }
            }
        }

        if (merged.Count == 0)
        {
            TypeSavedProps passthrough = BuildPassthrough(baseProps, inherited);
            HierarchyCache[type] = passthrough;
            return passthrough;
        }

        return FinalizeMerged(type, inherited, merged, replacedNames);
    }

    private static void AddReflectedProperty(
        Type type,
        string propName,
        bool inheritAttr,
        List<SavedPropEntry> merged,
        HashSet<string> replacedNames)
    {
        try
        {
            PropertyInfo? prop = type.GetProperty(propName, DeclaredInstanceFlags);
            if (prop != null)
            {
                SavedPropertyAttribute? attr = prop.GetCustomAttribute<SavedPropertyAttribute>(inherit: inheritAttr);
                if (attr != null)
                {
                    replacedNames.Add(prop.Name);
                    merged.Add(new SavedPropEntry(prop, attr.order, IsPropertyInheritable(prop)));
                }
                return;
            }
        }
        catch (AmbiguousMatchException)
        {
        }

        // Fallback if property name is ambiguous or explicit-interface shaped
        foreach (PropertyInfo prop in type.GetProperties(DeclaredInstanceFlags))
        {
            if (!string.Equals(prop.Name, propName, StringComparison.Ordinal))
            {
                continue;
            }

            SavedPropertyAttribute? attr = prop.GetCustomAttribute<SavedPropertyAttribute>(inherit: inheritAttr);
            if (attr != null)
            {
                replacedNames.Add(prop.Name);
                merged.Add(new SavedPropEntry(prop, attr.order, IsPropertyInheritable(prop)));
            }
        }
    }

    private static TypeSavedProps ComputeViaReflectionFallback(Type type, TypeSavedProps baseProps, SavedPropEntry[] inherited)
    {
        PropertyInfo[] declared = type.GetProperties(DeclaredInstanceFlags);
        List<SavedPropEntry>? merged = null;
        HashSet<string>? replacedNames = null;

        for (int i = 0; i < declared.Length; i++)
        {
            PropertyInfo prop = declared[i];
            SavedPropertyAttribute? attr = null;

            if (prop.IsDefined(typeof(SavedPropertyAttribute), inherit: false))
            {
                attr = prop.GetCustomAttribute<SavedPropertyAttribute>(inherit: false);
            }
            else if (inherited.Length > 0 && ContainsPropertyName(inherited, prop.Name))
            {
                attr = prop.GetCustomAttribute<SavedPropertyAttribute>(inherit: true);
            }

            if (attr == null)
            {
                continue;
            }

            merged ??= new List<SavedPropEntry>(inherited.Length + 2);
            replacedNames ??= new HashSet<string>(StringComparer.Ordinal);
            replacedNames.Add(prop.Name);
            merged.Add(new SavedPropEntry(prop, attr.order, IsPropertyInheritable(prop)));
        }

        if (merged == null)
        {
            TypeSavedProps passthrough = BuildPassthrough(baseProps, inherited);
            HierarchyCache[type] = passthrough;
            return passthrough;
        }

        return FinalizeMerged(type, inherited, merged, replacedNames!);
    }

    private static TypeSavedProps BuildPassthrough(TypeSavedProps baseProps, SavedPropEntry[] inherited)
    {
        if (inherited.Length == 0)
        {
            return EmptyProps;
        }

        if (ReferenceEquals(inherited, baseProps.AllEntries))
        {
            return baseProps;
        }

        var sortedList = new List<PropertyInfo>(inherited.Length);
        for (int i = 0; i < inherited.Length; i++)
        {
            sortedList.Add(inherited[i].Property);
        }

        return new TypeSavedProps(inherited, inherited, sortedList);
    }

    private static TypeSavedProps FinalizeMerged(
        Type type,
        SavedPropEntry[] inherited,
        List<SavedPropEntry> merged,
        HashSet<string> replacedNames)
    {
        for (int i = 0; i < inherited.Length; i++)
        {
            if (!replacedNames.Contains(inherited[i].Property.Name))
            {
                merged.Add(inherited[i]);
            }
        }

        merged.Sort(static (a, b) =>
        {
            int orderCmp = a.Order.CompareTo(b.Order);
            return orderCmp != 0 ? orderCmp : string.CompareOrdinal(a.Property.Name, b.Property.Name);
        });

        SavedPropEntry[] allArray = merged.ToArray();
        var inheritableList = new List<SavedPropEntry>(allArray.Length);
        var propList = new List<PropertyInfo>(allArray.Length);

        for (int i = 0; i < allArray.Length; i++)
        {
            propList.Add(allArray[i].Property);
            if (allArray[i].IsInheritable)
            {
                inheritableList.Add(allArray[i]);
            }
        }

        SavedPropEntry[] inheritableArray = inheritableList.Count == allArray.Length
            ? allArray
            : inheritableList.ToArray();

        var computed = new TypeSavedProps(allArray, inheritableArray, propList);
        HierarchyCache[type] = computed;
        return computed;
    }

    private static bool ContainsPropertyName(SavedPropEntry[] entries, string name)
    {
        for (int i = 0; i < entries.Length; i++)
        {
            if (string.Equals(entries[i].Property.Name, name, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsPropertyInheritable(PropertyInfo prop)
    {
        MethodInfo? getter = prop.GetGetMethod(nonPublic: true);
        if (getter != null && !getter.IsPrivate)
        {
            return true;
        }

        MethodInfo? setter = prop.GetSetMethod(nonPublic: true);
        return setter != null && !setter.IsPrivate;
    }
}
