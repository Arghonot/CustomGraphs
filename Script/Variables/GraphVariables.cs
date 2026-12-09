using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace CustomGraph
{
    // NOTE: This class is functional but in early-stage design.
    // It will be progressively refactored post-release (V2+) for performance, clarity, and encapsulation.
    //
    // Integrity contract (GH-VAR-001):
    // - The typed serialized lists below are the authority. The three GUID dictionaries are transient
    //   indexes rebuilt from them and published only once fully built.
    // - GUID lookups are exact. Strict lookups throw (ArgumentNullException for a null GUID,
    //   KeyNotFoundException for an unknown GUID) and never fall back to another variable.
    //   The Try* methods return false instead.
    // - Every mutation validates its GUIDs, destination key, type, wrapper and value first and only
    //   then updates the lists and the indexes together. A rejected operation leaves the store unchanged.
    // - Malformed serialized entries (null entries, missing or duplicate GUIDs, incompatible wrappers)
    //   are kept untouched in the serialized lists, left out of the indexes and reported through
    //   IntegrityIssues.
    // - GUID occupancy is decided by every serialized record, indexed or not: a GUID held by any
    //   non-null record in any list (including retained duplicates and incompatible wrappers) is never
    //   accepted as a new or destination GUID.
    // - Ambiguity policy: when several serialized records share a GUID, the rebuild deterministically
    //   indexes the first one (lists in type-registry order, then list order). Reads resolve to that
    //   record. GUID-based mutations are rejected without changing either record. Fix the duplicate
    //   serialized records in the asset before editing them by GUID.
    // - Removal callbacks: Remove notifies the wrapper's OnRemoveInstance subscribers while the variable
    //   is still stored and readable. During that notification every mutation of this store is rejected
    //   with InvalidOperationException (reads stay allowed). A subscriber exception aborts the removal
    //   and leaves the store unchanged. Direct writes to legacy public lists, indexes or stored values
    //   during this notification are rolled back. After the notification the removal is committed.
    // - Each indexed mutable wrapper belongs to one store. Use CreateCopy to insert it in another.
    [Serializable]
    public partial class GraphVariables : ISerializationCallbackReceiver, IEnumerable
    {
        public string GUID = Guid.NewGuid().ToString();

        // C# types
        [SerializeField] public List<floatVariable> Floats = new List<floatVariable>();
        [SerializeField] public List<LongVariable> Longs = new List<LongVariable>();
        [SerializeField] public List<BoolVariable> Bools = new List<BoolVariable>();
        [SerializeField] public List<IntVariable> Ints = new List<IntVariable>();
        [SerializeField] public List<DoubleVariable> Doubles = new List<DoubleVariable>();
        [SerializeField] public List<StringVariable> Strings = new List<StringVariable>();

        // Unity types
        [SerializeField] public List<AnimationCurveVariable> AnimationCurves = new List<AnimationCurveVariable>();
        [SerializeField] public List<TransformVariable> Transforms = new List<TransformVariable>();
        [SerializeField] public List<NavMeshAgentVariable> NavmeshAgents = new List<NavMeshAgentVariable>();
        [SerializeField] public List<GameObjectVariable> GameOjbects = new List<GameObjectVariable>();
        [SerializeField] public List<Vector3Variable> Vector3s = new List<Vector3Variable>();
        [SerializeField] public List<QuaternionVariable> Quaternions = new List<QuaternionVariable>();

        [HideInInspector] public Dictionary<string, string> GuidToNames;
        [HideInInspector] public Dictionary<string, Type> GuidToType;
        [HideInInspector] public Dictionary<string, VariableStorageRoot> GuidToStorage;
        [HideInInspector]
        public Dictionary<string, string> PublicGUIDsToNames
        {
            get
            {
                return GuidToNames;
            }
        }
        [HideInInspector]
        public Dictionary<string, Type> PublicGUIDsToType
        {
            get
            {
                return GuidToType;
            }
        }

        protected Dictionary<KeyValuePair<string, Type>, string> NameTypeToGuid;

        public event Action<string> OnDataAddedOrRemoved;

        [NonSerialized] private List<string> _integrityIssues = new List<string>();
        [NonSerialized] private int _removalNotificationDepth;
        [NonSerialized] private bool _notifyingGuidUpdate;

        #region Type registry

        // Describes one supported variable type: the stored value type, its wrapper type and the
        // serialized list field holding the wrappers.
        private sealed class StorageDescriptor
        {
            public readonly Type ValueType;
            public readonly Type WrapperType;
            public readonly FieldInfo ListField;

            public StorageDescriptor(Type valueType, Type wrapperType, FieldInfo listField)
            {
                ValueType = valueType;
                WrapperType = wrapperType;
                ListField = listField;
            }
        }

        private static readonly object RegistryLock = new object();
        private static volatile StorageDescriptor[] s_descriptors;
        private static Dictionary<Type, StorageDescriptor> s_descriptorByValueType;
        private static string[] s_registryIssues = new string[0];

        private static StorageDescriptor[] Descriptors
        {
            get
            {
                EnsureRegistry();
                return s_descriptors;
            }
        }

        // Discovers the wrapper types once, validates them and publishes an immutable registry.
        // Wrappers without a StorableType attribute, with a value type that differs from their
        // VariableStorage<T> argument, without a matching serialized list, or registering a value
        // type twice are left out and reported once.
        private static void EnsureRegistry()
        {
            if (s_descriptors != null) return;

            lock (RegistryLock)
            {
                if (s_descriptors != null) return;

                var descriptors = new List<StorageDescriptor>();
                var byValueType = new Dictionary<Type, StorageDescriptor>();
                var issues = new List<string>();
                FieldInfo[] fields = typeof(GraphVariables).GetFields(BindingFlags.Instance | BindingFlags.Public);

                foreach (Type wrapperType in GetAllStorableTypes())
                {
                    if (wrapperType.IsAbstract || wrapperType.ContainsGenericParameters) continue;

                    StorableType attribute = (StorableType)Attribute.GetCustomAttribute(wrapperType, typeof(StorableType));
                    if (attribute == null || attribute.ReferenceType == null)
                    {
                        issues.Add($"Wrapper type '{wrapperType.FullName}' has no StorableType attribute and is not supported.");
                        continue;
                    }

                    Type valueType = attribute.ReferenceType;
                    Type wrappedType = GetWrapperValueType(wrapperType);
                    if (wrappedType != valueType)
                    {
                        issues.Add($"Wrapper type '{wrapperType.FullName}' declares StorableType({valueType.FullName}) but stores '{(wrappedType == null ? "nothing" : wrappedType.FullName)}'; it is not supported.");
                        continue;
                    }

                    Type listType = typeof(List<>).MakeGenericType(wrapperType);
                    FieldInfo listField = fields.FirstOrDefault(f => f.FieldType == listType);
                    if (listField == null)
                    {
                        issues.Add($"Wrapper type '{wrapperType.FullName}' has no serialized List<{wrapperType.Name}> field in GraphVariables; it is not supported.");
                        continue;
                    }

                    if (byValueType.ContainsKey(valueType))
                    {
                        issues.Add($"Wrapper type '{wrapperType.FullName}' registers '{valueType.FullName}' which is already stored by '{byValueType[valueType].WrapperType.FullName}'; it is ignored.");
                        continue;
                    }

                    var descriptor = new StorageDescriptor(valueType, wrapperType, listField);
                    descriptors.Add(descriptor);
                    byValueType.Add(valueType, descriptor);
                }

                s_descriptorByValueType = byValueType;
                s_registryIssues = issues.ToArray();
                s_descriptors = descriptors.ToArray();

                foreach (var issue in issues)
                {
                    Debug.LogWarning("[GraphHelpers] GraphVariables type registry: " + issue);
                }
            }
        }

        private static Type GetWrapperValueType(Type wrapperType)
        {
            for (Type current = wrapperType; current != null; current = current.BaseType)
            {
                if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(VariableStorage<>))
                {
                    return current.GetGenericArguments()[0];
                }
            }

            return null;
        }

        private static bool TryGetDescriptor(Type valueType, out StorageDescriptor descriptor)
        {
            descriptor = null;
            if (valueType == null) return false;
            EnsureRegistry();
            return s_descriptorByValueType.TryGetValue(valueType, out descriptor);
        }

        /// <summary>True when values of <paramref name="valueType"/> can be stored.</summary>
        public static bool IsSupportedType(Type valueType)
        {
            return TryGetDescriptor(valueType, out _);
        }

        /// <summary>Supported value types, in storage enumeration order.</summary>
        public static Type[] GetSupportedTypes()
        {
            return Descriptors.Select(x => x.ValueType).ToArray();
        }

        /// <summary>Problems found while discovering wrapper types (normally empty).</summary>
        public static IReadOnlyList<string> RegistryIssues
        {
            get
            {
                EnsureRegistry();
                return s_registryIssues;
            }
        }

        private IList GetList(StorageDescriptor descriptor)
        {
            return (IList)descriptor.ListField.GetValue(this);
        }

        private IList GetOrCreateList(StorageDescriptor descriptor)
        {
            IList list = GetList(descriptor);

            if (list == null)
            {
                list = (IList)Activator.CreateInstance(descriptor.ListField.FieldType);
                descriptor.ListField.SetValue(this, list);
            }

            return list;
        }

        #endregion

        #region Inner storage management

        public GraphVariables()
        {
            ReinitObjectDictionnary();
        }

        public void OnBeforeSerialize() { }

        public void OnAfterDeserialize()
        {
            RequireMutable(nameof(OnAfterDeserialize));
            ReinitObjectDictionnary();
        }

        /// <summary>Rebuilds the GUID indexes from the serialized lists.</summary>
        public void RebuildIndexes()
        {
            RequireMutable(nameof(RebuildIndexes));
            ReinitObjectDictionnary();
        }

        // Builds the three indexes in local dictionaries and publishes them together. The serialized
        // lists are never modified here, so invalid entries keep their identity and data.
        // No Unity API is used: this runs from OnAfterDeserialize, possibly off the main thread.
        [ContextMenu("ReinitObjectDictionnary")]
        private void ReinitObjectDictionnary()
        {
            var names = new Dictionary<string, string>();
            var types = new Dictionary<string, Type>();
            var storages = new Dictionary<string, VariableStorageRoot>();
            var locations = new Dictionary<string, string>();
            var issues = new List<string>();

            foreach (var descriptor in Descriptors)
            {
                string fieldName = descriptor.ListField.Name;
                IList list = GetList(descriptor);

                if (list == null)
                {
                    issues.Add($"{Describe()}: serialized list '{fieldName}' is null; it is treated as empty.");
                    continue;
                }

                for (int i = 0; i < list.Count; i++)
                {
                    string location = $"{fieldName}[{i}]";
                    VariableStorageRoot entry = list[i] as VariableStorageRoot;

                    if (entry == null)
                    {
                        issues.Add($"{Describe()}: entry {location} is null; it is ignored.");
                        continue;
                    }

                    if (entry.Owner != null && entry.Owner != this)
                    {
                        issues.Add($"{Describe()}: entry {location} (GUID '{entry.GUID}') belongs to another store; it is kept but not indexed.");
                        continue;
                    }

                    Type declaredType = TryGetDeclaredValueType(entry);
                    if (!descriptor.WrapperType.IsInstanceOfType(entry) || declaredType != descriptor.ValueType)
                    {
                        issues.Add($"{Describe()}: entry {location} (GUID '{entry.GUID}', name '{entry.Name}') is a '{entry.GetType().FullName}' storing '{(declaredType == null ? "unknown" : declaredType.FullName)}', incompatible with list '{fieldName}' of {descriptor.ValueType.FullName}; it is not indexed.");
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(entry.GUID))
                    {
                        issues.Add($"{Describe()}: entry {location} (name '{entry.Name}') has no GUID; it is kept but not indexed.");
                        continue;
                    }

                    if (storages.ContainsKey(entry.GUID))
                    {
                        issues.Add($"{Describe()}: entry {location} (name '{entry.Name}') duplicates GUID '{entry.GUID}' already used by {locations[entry.GUID]} (name '{storages[entry.GUID].Name}'); the duplicate is kept but not indexed.");
                        continue;
                    }

                    storages.Add(entry.GUID, entry);
                    names.Add(entry.GUID, entry.Name);
                    types.Add(entry.GUID, descriptor.ValueType);
                    locations.Add(entry.GUID, location);
                }
            }

            var retainedEntries = new HashSet<VariableStorageRoot>(storages.Values);
            if (GuidToStorage != null)
            {
                foreach (var entry in GuidToStorage.Values)
                    if (entry != null && entry.Owner == this && !retainedEntries.Contains(entry)) entry.Owner = null;
            }
            foreach (var entry in retainedEntries) entry.Owner = this;
            GuidToStorage = storages;
            GuidToNames = names;
            GuidToType = types;
            _integrityIssues = issues;
        }

        /// <summary>Problems found by the last index rebuild. The offending entries are kept in the lists but not indexed.</summary>
        public IReadOnlyList<string> IntegrityIssues
        {
            get
            {
                if (_integrityIssues == null) _integrityIssues = new List<string>();
                return _integrityIssues;
            }
        }

        public bool HasIntegrityIssues => _integrityIssues != null && _integrityIssues.Count > 0;

        /// <summary>Logs the integrity issues of this store with the owning asset as context. Returns the number of issues.</summary>
        public int ReportIntegrityIssues(UnityEngine.Object context, string owner)
        {
            if (!HasIntegrityIssues) return 0;

            foreach (var issue in _integrityIssues)
            {
                Debug.LogWarning($"[GraphHelpers] {owner}: {issue}", context);
            }

            return _integrityIssues.Count;
        }

        private string Describe()
        {
            return $"GraphVariables '{GUID}'";
        }

        #endregion

        #region Functions for UI management

        public int GetAmountOfGUIFields()
        {
            return GuidToNames.Count + GuidToType.Count;
        }

        public string[] getAllGuids()
        {
            return GuidToNames.Select(x => x.Key).ToArray();
        }

        public static Type[] getPossibleTypes()
        {
            List<Type> possibleTypes = new List<Type>();
            var storedTypes = GetAllStorableTypes();

            storedTypes.ForEach(x =>
            {
                possibleTypes.Add(((StorableType)Attribute.GetCustomAttribute(x, typeof(StorableType))).ReferenceType);
            });

            return possibleTypes.ToArray();
        }

        public string GetName(string guid)
        {
            ResolveEntry(guid, nameof(GetName));
            return GuidToNames[guid];
        }

        public bool TryGetName(string guid, out string name)
        {
            name = null;
            if (!TryGetContainerInstance(guid, out _)) return false;
            return GuidToNames.TryGetValue(guid, out name);
        }

        public string[] GetAllNames()
        {
            return GuidToNames.Select(x => x.Value).ToArray();
        }

        // Names in the order of the requested GUIDs so callers can pair them by position.
        // Unknown and null GUIDs are omitted.
        public string[] GetNames(string[] guids)
        {
            if (guids == null) return new string[0];

            var names = new List<string>(guids.Length);
            foreach (var guid in guids)
            {
                if (guid != null && GuidToNames.TryGetValue(guid, out string name))
                {
                    names.Add(name);
                }
            }

            return names.ToArray();
        }

        // GUIDs of the indexed variables of the given value type, in serialized list order.
        // Unsupported types have no variables.
        public string[] GetGUIDsForType(Type type)
        {
            if (!TryGetDescriptor(type, out StorageDescriptor descriptor)) return new string[0];

            IList list = GetList(descriptor);
            if (list == null) return new string[0];

            var guids = new List<string>(list.Count);
            foreach (var item in list)
            {
                VariableStorageRoot entry = item as VariableStorageRoot;
                if (IsIndexed(entry)) guids.Add(entry.GUID);
            }

            return guids.ToArray();
        }

        // TODO store this in a static list on GraphVariableStorage's constructor
        public static List<Type> GetAllStorableTypes()
        {
            return Assembly.GetAssembly(typeof(VariableStorageRoot)).GetTypes().Where(t => typeof(VariableStorageRoot).IsAssignableFrom(t) && t != typeof(VariableStorageRoot) && t != typeof(VariableStorage<>)).ToList();
        }

        #endregion

        #region Variable storage management

        public void Remove(string Guid)
        {
            RequireMutable(nameof(Remove));
            VariableStorageRoot entry = ResolveEntry(Guid, nameof(Remove));
            StorageDescriptor descriptor = ResolveIndexedDescriptor(Guid, nameof(Remove));
            RequireUnambiguous(Guid, nameof(Remove));
            IList list = GetList(descriptor);

            int index = IndexOfReference(list, entry);
            if (index < 0)
            {
                throw new InvalidOperationException($"Remove: variable '{Guid}' is indexed but missing from list '{descriptor.ListField.Name}' in {Describe()}. Nothing was removed; rebuild the indexes.");
            }

            // Wrapper subscribers are told before the removal, while the variable is still readable.
            // Store mutations are rejected during this notification (see the class contract).
            if (entry.OnRemoveInstance != null)
            {
                Action<bool> restore = CaptureStoreState();
                bool notified = false;
                _removalNotificationDepth++;
                try
                {
                    entry.OnDestroy();
                    notified = true;
                }
                finally
                {
                    _removalNotificationDepth--;
                    restore(!notified);
                }
            }

            list.RemoveAt(index);
            GuidToStorage.Remove(Guid);
            GuidToNames.Remove(Guid);
            GuidToType.Remove(Guid);
            entry.Owner = null;
            VariableStorageRoot.NotifyObservers(OnDataAddedOrRemoved, Guid, nameof(Remove));
        }

        // Legacy public fields remain accessible during notifications. Capture the owned data
        // so writes that bypass the normal mutation guard cannot affect the store.
        private Action<bool> CaptureStoreState()
        {
            string storeGuid = GUID;
            var rows = Descriptors.Select(descriptor =>
            {
                IList list = GetList(descriptor);
                return (descriptor, list, records: list?.Cast<object>().ToArray() ?? Array.Empty<object>());
            }).ToArray();
            var entries = rows.SelectMany(row => row.records).OfType<VariableStorageRoot>().Distinct()
                .Where(entry => entry.Owner == null || entry.Owner == this).Select(CaptureVariableState).ToArray();
            var names = GuidToNames;
            var types = GuidToType;
            var storages = GuidToStorage;
            var restoreNames = CaptureIndex(names);
            var restoreTypes = CaptureIndex(types);
            var restoreStorages = CaptureIndex(storages);

            return restoreSubscriptions =>
            {
                GUID = storeGuid;
                foreach (var row in rows)
                {
                    if (!ReferenceEquals(GetList(row.descriptor), row.list))
                        row.descriptor.ListField.SetValue(this, row.list);
                    if (row.list == null || row.list.Cast<object>().SequenceEqual(row.records)) continue;
                    row.list.Clear();
                    foreach (var record in row.records) row.list.Add(record);
                }
                foreach (var restore in entries) restore(restoreSubscriptions);
                restoreNames();
                restoreTypes();
                restoreStorages();
                GuidToNames = names;
                GuidToType = types;
                GuidToStorage = storages;
            };
        }

        private static Action<bool> CaptureVariableState(VariableStorageRoot entry)
        {
            string guid = entry.GUID;
            string name = entry.Name;
            var guidObservers = entry.OnUpdateGUID;
            var removalObservers = entry.OnRemoveInstance;
            Type valueType = TryGetDeclaredValueType(entry);
            bool hasValue = valueType != null && TryGetDescriptor(valueType, out var descriptor) &&
                descriptor.WrapperType.IsInstanceOfType(entry);
            object value = hasValue ? entry.GetValue() : null;
            var curve = value as AnimationCurve;
            var keys = curve?.keys;
            WrapMode before = curve?.preWrapMode ?? default;
            WrapMode after = curve?.postWrapMode ?? default;
            return restoreSubscriptions =>
            {
                entry.GUID = guid;
                entry.Name = name;
                if (restoreSubscriptions)
                {
                    entry.OnUpdateGUID = guidObservers;
                    entry.OnRemoveInstance = removalObservers;
                }
                if (!hasValue) return;
                object currentValue = entry.GetValue();
                bool unchanged = valueType.IsValueType ? Equals(currentValue, value) : ReferenceEquals(currentValue, value);
                if (!unchanged) entry.SetValue(value);
                if (curve == null) return;
                if (!curve.keys.SequenceEqual(keys)) curve.keys = keys;
                if (curve.preWrapMode != before) curve.preWrapMode = before;
                if (curve.postWrapMode != after) curve.postWrapMode = after;
            };
        }

        private static Action CaptureIndex<T>(Dictionary<string, T> index)
        {
            var records = index.ToArray();
            return () =>
            {
                if (index.SequenceEqual(records)) return;
                index.Clear();
                foreach (var record in records) index.Add(record.Key, record.Value);
            };
        }

        public void Flush()
        {
            RequireMutable(nameof(Flush));

            foreach (var entry in GuidToStorage.Values)
                if (entry != null && entry.Owner == this) entry.Owner = null;

            foreach (var descriptor in Descriptors)
            {
                GetList(descriptor)?.Clear();
            }

            GuidToNames.Clear();
            GuidToType.Clear();
            GuidToStorage.Clear();
            _integrityIssues = new List<string>();
        }

        #endregion

        #region Add

        // Copies a single variable (name and value, following SetAsCopy's existing copy policy) into
        // this store under a new GUID, or under optionalGUID when given, and indexes it completely.
        public string CreateCopy(object variableInstanceToCopy, string optionalGUID = "")
        {
            RequireMutable(nameof(CreateCopy));

            if (variableInstanceToCopy == null)
            {
                throw new ArgumentNullException(nameof(variableInstanceToCopy), $"CreateCopy: no variable to copy into {Describe()}.");
            }

            if (optionalGUID == null)
            {
                throw new ArgumentNullException(nameof(optionalGUID), $"CreateCopy: the target GUID is null in {Describe()}; pass \"\" to generate one.");
            }

            VariableStorageRoot source = variableInstanceToCopy as VariableStorageRoot;
            if (source == null)
            {
                throw new ArgumentException($"CreateCopy: '{variableInstanceToCopy.GetType().FullName}' is not a variable wrapper.", nameof(variableInstanceToCopy));
            }

            Type valueType = TryGetDeclaredValueType(source);
            StorageDescriptor descriptor = RequireDescriptor(valueType, nameof(CreateCopy));
            RequireCompatibleWrapper(descriptor, source, nameof(CreateCopy));

            if (optionalGUID != "")
            {
                RequireNewGuid(optionalGUID, nameof(CreateCopy));
            }

            Type variableContainerType = source.GetType();
            object newVariableContainerInstance = Activator.CreateInstance(variableContainerType);
            MethodInfo initializationMethod = variableContainerType.GetMethod("SetAsCopy");
            VariableStorageRoot copy = (VariableStorageRoot)initializationMethod.Invoke(newVariableContainerInstance, new object[]
            {
                source
            });

            if (optionalGUID != "")
            {
                // The copy is a fresh instance without subscribers: no GUID notification is due.
                copy.GUID = optionalGUID;
            }
            else
            {
                RequireNewGuid(copy.GUID, nameof(CreateCopy));
            }

            InsertEntry(descriptor, copy);

            VariableStorageRoot.NotifyObservers(OnDataAddedOrRemoved, copy.GUID, nameof(CreateCopy));
            return copy.GUID;
        }

        public string Add(VariableStorageRoot newVal, Type type)
        {
            RequireMutable(nameof(Add));
            StorageDescriptor descriptor = RequireDescriptor(type, nameof(Add));

            if (newVal == null)
            {
                throw new ArgumentNullException(nameof(newVal), $"Add: no variable wrapper given for {type.FullName} in {Describe()}.");
            }

            RequireCompatibleWrapper(descriptor, newVal, nameof(Add));
            RequireNewGuid(newVal.GUID, nameof(Add));

            if (newVal.Owner != null && newVal.Owner != this)
                throw new ArgumentException($"Add: the wrapper already belongs to another store. Use CreateCopy to copy it into {Describe()}.", nameof(newVal));

            if (GuidToStorage.Values.Any(x => ReferenceEquals(x, newVal)) || FindRecordLocations(x => ReferenceEquals(x, newVal)).Count > 0)
            {
                throw new ArgumentException($"Add: this wrapper instance is already stored in {Describe()}.", nameof(newVal));
            }

            InsertEntry(descriptor, newVal);
            VariableStorageRoot.NotifyObservers(OnDataAddedOrRemoved, newVal.GUID, nameof(Add));

            return newVal.GUID;
        }

        // An empty guid ("") generates a new GUID.
        public string Add(Type typeToAdd, string Name = "", string guid = "")
        {
            RequireMutable(nameof(Add));
            StorageDescriptor descriptor = RequireDescriptor(typeToAdd, nameof(Add));

            if (guid == null)
            {
                throw new ArgumentNullException(nameof(guid), $"Add: the GUID is null in {Describe()}; pass \"\" to generate one.");
            }

            if (guid != "")
            {
                RequireNewGuid(guid, nameof(Add));
            }

            VariableStorageRoot newVariableStorage = (VariableStorageRoot)Activator.CreateInstance(descriptor.WrapperType);
            newVariableStorage.Name = Name;

            if (guid != "")
            {
                newVariableStorage.GUID = guid;
            }
            else
            {
                RequireNewGuid(newVariableStorage.GUID, nameof(Add));
            }

            InsertEntry(descriptor, newVariableStorage);

            return newVariableStorage.GUID;
        }

        // Commit step shared by every insertion. All inputs are validated by the caller, so none of
        // these calls can fail and the lists and indexes are updated together.
        private void InsertEntry(StorageDescriptor descriptor, VariableStorageRoot entry)
        {
            IList list = GetOrCreateList(descriptor);

            list.Add(entry);
            GuidToStorage.Add(entry.GUID, entry);
            GuidToNames.Add(entry.GUID, entry.Name);
            GuidToType.Add(entry.GUID, descriptor.ValueType);
            entry.Owner = this;
        }

        #endregion

        #region Validation

        private VariableStorageRoot ResolveEntry(string guid, string operation)
        {
            if (guid == null)
            {
                throw new ArgumentNullException(nameof(guid), $"{operation}: the variable GUID is null in {Describe()}.");
            }

            if (GuidToStorage.TryGetValue(guid, out VariableStorageRoot entry) && entry != null)
            {
                return entry;
            }

            throw new KeyNotFoundException($"{operation}: no variable with GUID '{guid}' in {Describe()} ({GuidToStorage.Count} variables).");
        }

        private StorageDescriptor ResolveIndexedDescriptor(string guid, string operation)
        {
            if (GuidToType.TryGetValue(guid, out Type valueType) && TryGetDescriptor(valueType, out StorageDescriptor descriptor))
            {
                return descriptor;
            }

            throw new InvalidOperationException($"{operation}: variable '{guid}' has no valid type index in {Describe()}. Nothing was changed; rebuild the indexes.");
        }

        private StorageDescriptor RequireDescriptor(Type valueType, string operation)
        {
            if (valueType == null)
            {
                throw new ArgumentNullException("type", $"{operation}: the variable type is null in {Describe()}.");
            }

            if (!TryGetDescriptor(valueType, out StorageDescriptor descriptor))
            {
                throw new ArgumentException($"{operation}: '{valueType.FullName}' is not a supported variable type. Supported types: {string.Join(", ", GetSupportedTypes().Select(x => x.Name))}.", "type");
            }

            return descriptor;
        }

        private void RequireCompatibleWrapper(StorageDescriptor descriptor, VariableStorageRoot wrapper, string operation)
        {
            Type declaredType = TryGetDeclaredValueType(wrapper);

            if (!descriptor.WrapperType.IsInstanceOfType(wrapper) || declaredType != descriptor.ValueType)
            {
                throw new ArgumentException($"{operation}: wrapper '{wrapper.GetType().FullName}' (GUID '{wrapper.GUID}', name '{wrapper.Name}') cannot be stored as {descriptor.ValueType.FullName}; expected '{descriptor.WrapperType.FullName}'.");
            }
        }

        private void RequireNewGuid(string guid, string operation)
        {
            if (guid == null)
            {
                throw new ArgumentNullException(nameof(guid), $"{operation}: the variable GUID is null in {Describe()}.");
            }

            if (string.IsNullOrWhiteSpace(guid))
            {
                throw new ArgumentException($"{operation}: the variable GUID '{guid}' is empty in {Describe()}.", nameof(guid));
            }

            if (GuidToStorage.ContainsKey(guid) || GuidToNames.ContainsKey(guid) || GuidToType.ContainsKey(guid))
            {
                throw new ArgumentException($"{operation}: a variable with GUID '{guid}' already exists in {Describe()}.", nameof(guid));
            }

            // Retained records (duplicates, incompatible wrappers) are not indexed but still own their GUID.
            List<string> holders = FindRecordLocations(x => string.Equals(x.GUID, guid, StringComparison.Ordinal));
            if (holders.Count > 0)
            {
                throw new ArgumentException($"{operation}: GUID '{guid}' is held by unindexed serialized record(s) {string.Join(", ", holders)} in {Describe()}; it cannot be reused.", nameof(guid));
            }
        }

        // Rejects mutations of a GUID shared by several serialized records (see the
        // ambiguity policy in the class contract).
        private void RequireUnambiguous(string guid, string operation)
        {
            List<string> holders = FindRecordLocations(x => string.Equals(x.GUID, guid, StringComparison.Ordinal));
            if (holders.Count > 1)
            {
                throw new InvalidOperationException($"{operation}: GUID '{guid}' is ambiguous in {Describe()}: it is held by serialized records {string.Join(", ", holders)}. Nothing was changed; fix the duplicate records in the asset first.");
            }
        }

        private void RequireMutable(string operation)
        {
            if (_removalNotificationDepth > 0)
            {
                throw new InvalidOperationException($"{operation}: {Describe()} is notifying OnRemoveInstance subscribers of a removal; the store cannot be modified until Remove completes.");
            }
            if (_notifyingGuidUpdate)
            {
                throw new InvalidOperationException($"{operation}: {Describe()} is notifying OnUpdateGUID subscribers; the store cannot be modified until the notification completes.");
            }
        }

        // Locations ("Field[index]") of every non-null serialized record matching the predicate, in
        // type-registry and list order. Indexed and retained records are both included.
        private List<string> FindRecordLocations(Func<VariableStorageRoot, bool> predicate)
        {
            var locations = new List<string>();

            foreach (var descriptor in Descriptors)
            {
                IList list = GetList(descriptor);
                if (list == null) continue;

                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] is VariableStorageRoot entry && predicate(entry))
                    {
                        locations.Add($"{descriptor.ListField.Name}[{i}]");
                    }
                }
            }

            return locations;
        }

        private static void RequireAssignableValue(Type valueType, object value, string variable, string operation)
        {
            if (value == null)
            {
                if (valueType.IsValueType)
                {
                    throw new ArgumentNullException("value", $"{operation}: variable '{variable}' stores {valueType.FullName}, which cannot be null.");
                }

                return;
            }

            if (!valueType.IsInstanceOfType(value))
            {
                throw new InvalidCastException($"{operation}: variable '{variable}' stores {valueType.FullName}; a {value.GetType().FullName} value cannot be assigned.");
            }
        }

        private bool IsIndexed(VariableStorageRoot entry)
        {
            return entry != null
                && entry.GUID != null
                && GuidToStorage.TryGetValue(entry.GUID, out VariableStorageRoot indexed)
                && ReferenceEquals(indexed, entry);
        }

        private static int IndexOfReference(IList list, object item)
        {
            if (list == null) return -1;

            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], item)) return i;
            }

            return -1;
        }

        private static Type TryGetDeclaredValueType(VariableStorageRoot container)
        {
            if (container == null) return null;

            StorableType containerMetadata = (StorableType)Attribute.GetCustomAttribute(container.GetType(), typeof(StorableType));
            return containerMetadata == null ? null : containerMetadata.ReferenceType;
        }

        #endregion

        #region Getters

        // Indexed variables, grouped by type in serialized list order. Malformed entries that the
        // rebuild left out of the indexes are skipped.
        public IEnumerator<VariableStorageRoot> GetEnumerator()
        {
            foreach (var descriptor in Descriptors)
            {
                IList list = GetList(descriptor);
                if (list == null) continue;

                foreach (var item in list)
                {
                    VariableStorageRoot entry = item as VariableStorageRoot;
                    if (IsIndexed(entry)) yield return entry;
                }
            }
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }

        public object TryGet(string name)
        {
            if (!GuidToNames.ContainsValue(name)) return null;
            string guid = GetGUIDFromName(name);

            return TryGetFromGUID(guid, out object value) ? value : null;
        }

        public T Get<T>(string name)
        {
            return (T)GetFromGUID(GetGUIDFromName(name));
        }

        public string GetGUIDFromName(string name)
        {
            return GuidToNames.Where(x => x.Value == name).FirstOrDefault().Key;
        }

        public bool ContainsName(string name)
        {
            return GuidToNames.ContainsValue(name);
        }

        public Type GetVariableType(string guid)
        {
            ResolveEntry(guid, nameof(GetVariableType));
            return GuidToType[guid];
        }

        public bool TryGetVariableType(string guid, out Type type)
        {
            type = null;
            if (!TryGetContainerInstance(guid, out _)) return false;
            return GuidToType.TryGetValue(guid, out type);
        }

        public int Count()
        {
            return GuidToStorage.Count;
        }

        public object GetFromGUID(string Guid)
        {
            return ResolveEntry(Guid, nameof(GetFromGUID)).GetValue();
        }

        public bool TryGetFromGUID(string guid, out object value)
        {
            value = null;
            if (!TryGetContainerInstance(guid, out VariableStorageRoot container)) return false;

            value = container.GetValue();
            return true;
        }

        public T GetVariableStorage<T>(string Guid) where T : VariableStorageRoot
        {
            VariableStorageRoot value = ResolveEntry(Guid, nameof(GetVariableStorage));

            if (value is T typed)
            {
                return typed;
            }

            throw new InvalidCastException($"GetVariableStorage: variable '{Guid}' is a {value.GetType().Name}, not a {typeof(T).Name}.");
        }

        public bool TryGetVariableStorage<T>(string guid, out T storage) where T : VariableStorageRoot
        {
            storage = null;
            if (!TryGetContainerInstance(guid, out VariableStorageRoot container)) return false;

            storage = container as T;
            return storage != null;
        }

        public VariableStorageRoot getContainerFromListFromID(string guid)
        {
            VariableStorageRoot entry = ResolveEntry(guid, nameof(getContainerFromListFromID));
            IList list = GetList(ResolveIndexedDescriptor(guid, nameof(getContainerFromListFromID)));
            return IndexOfReference(list, entry) >= 0 ? entry : null;
        }

        public T GetValue<T>(string guid)
        {
            return (T)ResolveEntry(guid, nameof(GetValue)).GetValue();
        }

        public bool TryGetValue<T>(string guid, out T value)
        {
            value = default(T);
            if (!TryGetContainerInstance(guid, out VariableStorageRoot container)) return false;

            object raw = container.GetValue();
            if (raw is T typed)
            {
                value = typed;
                return true;
            }

            // A null value is a successful result only for a variable whose declared type is a T.
            return raw == null
                && GuidToType.TryGetValue(guid, out Type declaredType)
                && declaredType != null
                && typeof(T).IsAssignableFrom(declaredType);
        }

        // Strict lookup: never returns another variable. Throws ArgumentNullException for a null
        // GUID and KeyNotFoundException for an unknown GUID. Use TryGetContainerInstance to probe.
        public VariableStorageRoot GetContainerInstance(string guid)
        {
            return ResolveEntry(guid, nameof(GetContainerInstance));
        }

        public bool TryGetContainerInstance(string guid, out VariableStorageRoot container)
        {
            container = null;
            if (guid == null || GuidToStorage == null) return false;

            return GuidToStorage.TryGetValue(guid, out container) && container != null;
        }

        private IEnumerable<IList> GetAllListOfContainers()
        {
            return Descriptors.Select(x => GetList(x));
        }

        // return the Variable storage type
        public Type GetContainerType(string guid)
        {
            return ((object)ResolveEntry(guid, nameof(GetContainerType))).GetType();
        }

        // Get the type of the variable stored
        public Type GetContainedType(string guid)
        {
            VariableStorageRoot container = ResolveEntry(guid, nameof(GetContainedType));

            return TryGetDeclaredValueType(container);
        }

        public string GetGUIDFromNameAndType(string name, Type type)
        {
            var possibleCandidate = GuidToNames.Where(x => x.Value == name);

            return possibleCandidate.Where(x => GuidToType[x.Key] == type).First().Key;
        }

        #endregion

        #region Setters

        // Sets an existing variable or, for an unknown GUID, adds a variable of type T under it
        // ("" generates a GUID). The value is validated before anything is added.
        public string SetWithGUID<T>(string guid, object obj)
        {
            RequireMutable(nameof(SetWithGUID));

            if (guid == null)
            {
                throw new ArgumentNullException(nameof(guid), $"SetWithGUID: the variable GUID is null in {Describe()}.");
            }

            if (GuidToStorage.ContainsKey(guid))
            {
                SetValue(guid, obj);
                return guid;
            }

            StorageDescriptor descriptor = RequireDescriptor(typeof(T), nameof(SetWithGUID));
            if (guid != "") RequireNewGuid(guid, nameof(SetWithGUID));
            RequireAssignableValue(descriptor.ValueType, obj, guid, nameof(SetWithGUID));

            string newGuid = Add(typeof(T), "", guid);
            GuidToStorage[newGuid].SetValue(obj);

            return newGuid;
        }

        // Sets the first variable with this name or adds a variable of type T named so.
        // The value is validated before anything is added.
        public string Set<T>(string name, object obj)
        {
            RequireMutable(nameof(Set));
            string guid = GetGUIDFromName(name);

            if (guid != null)
            {
                SetValue(guid, obj);
                return guid;
            }

            StorageDescriptor descriptor = RequireDescriptor(typeof(T), nameof(Set));
            RequireAssignableValue(descriptor.ValueType, obj, name, nameof(Set));

            guid = Add(typeof(T), name);
            GuidToStorage[guid].SetValue(obj);

            return guid;
        }

        // Replaces a variable GUID. The wrapper and all indexes are rekeyed before the wrapper's
        // OnUpdateGUID subscribers are notified, so they observe the new GUID only.
        internal void SetOwnedGuid(VariableStorageRoot owner, string to)
        {
            RequireMutable(nameof(SetGUID));
            if (!TryGetContainerInstance(owner.GUID, out var indexed) || !ReferenceEquals(indexed, owner))
                throw new InvalidOperationException($"SetGUID: the wrapper's GUID '{owner.GUID}' does not identify that wrapper in {Describe()}. Rebuild the indexes before rekeying.");
            SetGUID(owner.GUID, to);
        }

        public void SetGUID(string from, string to)
        {
            RequireMutable(nameof(SetGUID));
            VariableStorageRoot container = ResolveEntry(from, nameof(SetGUID));

            if (to == null)
            {
                throw new ArgumentNullException(nameof(to), $"SetGUID: the new GUID for '{from}' is null in {Describe()}.");
            }

            if (string.Equals(from, to, StringComparison.Ordinal)) return;

            RequireNewGuid(to, nameof(SetGUID));
            StorageDescriptor descriptor = ResolveIndexedDescriptor(from, nameof(SetGUID));
            RequireUnambiguous(from, nameof(SetGUID));
            if (container.GUID != from || IndexOfReference(GetList(descriptor), container) < 0)
                throw new InvalidOperationException($"SetGUID: the index for '{from}' does not match the serialized wrapper in {Describe()}. Rebuild the indexes before rekeying.");

            container.GUID = to;

            GuidToNames.Remove(from);
            GuidToType.Remove(from);
            GuidToStorage.Remove(from);

            GuidToStorage.Add(to, container);
            GuidToNames.Add(to, container.Name);
            GuidToType.Add(to, descriptor.ValueType);

            if (container.OnUpdateGUID == null) return;
            Action<bool> restore = CaptureStoreState();
            _notifyingGuidUpdate = true;
            try
            {
                VariableStorageRoot.NotifyObservers(container.OnUpdateGUID, to, nameof(SetGUID), () => restore(false));
            }
            finally
            {
                _notifyingGuidUpdate = false;
            }
        }

        public void SetName(string guid, string name)
        {
            RequireMutable(nameof(SetName));
            VariableStorageRoot container = ResolveEntry(guid, nameof(SetName));
            RequireUnambiguous(guid, nameof(SetName));

            container.Name = name;
            GuidToNames[guid] = name;
        }

        public void SetValue(string Guid, object value)
        {
            RequireMutable(nameof(SetValue));
            VariableStorageRoot container = ResolveEntry(Guid, nameof(SetValue));
            StorageDescriptor descriptor = ResolveIndexedDescriptor(Guid, nameof(SetValue));
            RequireUnambiguous(Guid, nameof(SetValue));

            RequireAssignableValue(descriptor.ValueType, value, Guid, nameof(SetValue));
            container.SetValue(value);
        }

        #endregion

        #region Check

        public bool ContainName(string name)
        {
            return GuidToNames.ContainsValue(name);
        }

        public bool ContainsGuid(string guid)
        {
            return guid != null && GuidToStorage.ContainsKey(guid);
        }

        #endregion

        #region DEBUG

        public void CompareDictionnaries(GraphVariables otherStorage)
        {
            IEnumerable<IList> list = otherStorage.GetAllListOfContainers();
            var Containers = GetAllListOfContainers();

            Debug.Log("Containers");
            foreach (var item in list)
            {
                if (Containers.Contains(item))
                {
                    Debug.Log("True");
                }
                else
                {
                    Debug.Log("False container");
                }
            }

            Debug.Log("GUIDs");
            foreach (var item in otherStorage.getAllGuids())
            {
                if (GuidToNames.ContainsKey(item))
                {
                    Debug.Log("True");
                }
                else
                {
                    Debug.Log("GUIDs False : " + item);
                }
            }

            Debug.Log("Names");
            foreach (var item in otherStorage.GetAllNames())
            {
                if (GuidToNames.ContainsValue(item))
                {
                    Debug.Log("True");
                }
                else
                {
                    Debug.Log("Names False : " + item);
                }
            }

            foreach (var item in otherStorage.getAllGuids())
            {
                otherStorage.TryGetContainerInstance(item, out VariableStorageRoot other);
                TryGetContainerInstance(item, out VariableStorageRoot own);

                if (other != own)
                {
                    Debug.Log("Container not the same : " + item);
                }
                else
                {
                    Debug.Log("container equivalent : " + item);
                }

                Debug.Log($"{(GuidToNames.ContainsKey(item) ? $"guid for {GuidToNames[item]} do match at least" : "guid don't event match")}");
            }

        }

        public void DebugDictionnary()
        {
            Debug.Log("DebugDictionnaries = " + (Ints == null ? 0 : Ints.Count));
            foreach (var item in GuidToNames)
            {
                GuidToType.TryGetValue(item.Key, out Type type);
                Debug.Log("[" + item.Key + "] [" + item.Value + "] [" + type + "]");
            }

            foreach (var issue in IntegrityIssues)
            {
                Debug.LogWarning(issue);
            }
        }


        public new string ToString()
        {
            StringBuilder builder = new StringBuilder();
            builder.Append("DebugDictionnaries = " + (Ints == null ? 0 : Ints.Count));
            builder.AppendLine();
            foreach (var item in GuidToNames)
            {
                GuidToType.TryGetValue(item.Key, out Type type);
                TryGetFromGUID(item.Key, out object value);

                builder.Append(string.Join("", new string[]
                {
                    "[GUID][",
                    item.Key,
                    "] [Name][",
                    item.Value,
                    "] [Type][",
                    type == null ? "null" : type.ToString(),
                    "] [Value] [",
                    value == null ? "null" : value.ToString(),
                    "]\n"
                }));
            }

            return builder.ToString();
        }


        public void DebugDictionnaryInDepth()
        {
            foreach (var entry in this)
            {
                UnityEngine.Debug.Log(entry.GUID + " " + entry.Name + " " + entry.GetValue());
            }
        }

        public void DebugList(Type type)
        {
            if (!TryGetDescriptor(type, out StorageDescriptor descriptor))
            {
                Debug.Log($"{type} is not a supported variable type.");
                return;
            }

            IList vals = GetList(descriptor);

            Debug.Log(vals);
            Debug.Log(vals == null ? 0 : vals.Count);
        }

        // Full clone: one new wrapper per indexed variable, preserving the wrapper GUIDs.
        public GraphVariables CreateDeepCopy()
        {
            GraphVariables newStorage = new GraphVariables();

            foreach (var descriptor in Descriptors)
            {
                AddRow(newStorage, descriptor.ValueType, GetList(descriptor));
            }

            return newStorage;
        }

        private void AddRow(GraphVariables newStorage, Type type, IList list)
        {
            if (list == null) return;

            foreach (var item in list)
            {
                VariableStorageRoot entry = item as VariableStorageRoot;

                // Malformed entries are reported by the rebuild and not copied.
                if (!IsIndexed(entry)) continue;

                newStorage.Add((VariableStorageRoot)entry.Clone(), type);
            }
        }

        #endregion
    }
}
