using System.Linq;
using UnityEngine;

namespace CustomGraph
{
    [System.Serializable]
    [CreateNodeMenu("Graph/BlackboardVariable")]
    [NodeTint(ColorProfile.Input)]
    public class BlackBoardVariable : NodeBase
    {
        [SerializeField] public int VariableIndex;
        public string guid => _guid;
        [SerializeField] private string _guid = string.Empty;
        public string variableName => _variableName;
        [SerializeField] private string _variableName = string.Empty;

        public Blackboard Blackboard => ((GraphBase)graph).blackboard;
        private bool isGuidSet => string.IsNullOrWhiteSpace(_guid);
        private bool isNameSet => !string.IsNullOrWhiteSpace(_variableName);

        private new void OnEnable()
        {
            base.OnEnable();
            // A stale GUID keeps the last known name instead of reading another variable.
            if (isGuidSet && Blackboard.storage.TryGetName(guid, out string storedName))
            {
                _variableName = storedName;
            }
        }

        protected override void Init() => ChooseFirstVariable();

        private void ChooseFirstVariable()
        {
            if (Ports.Count() != 0) return;

            string guid = Blackboard.storage.getAllGuids()[0];

            SetVariable(Blackboard.storage.GetName(guid), guid, 0);
        }

        public void SetVariable(string newname, string newuid, int newIndex)
        {
            var type = Blackboard.GetVariableType(newuid);

            if (isNameSet)
            {
                if (GetOutputPort("Output") != null) RemoveDynamicPort("Output");
            }

            if (GetOutputPort("Output") == null) AddDynamicOutput(type, ConnectionType.Multiple, TypeConstraint.Strict, "Output");

            UpdateGUID(newuid);

            VariableIndex = newIndex;
            _variableName = newname;
        }

        private void UpdateGUID(string to)
        {
            // Strict lookup: binding to an unknown GUID fails instead of binding another variable.
            var toVariableInstance = Blackboard.storage.GetContainerInstance(to);
            UnregisterPreviousVariable();
            // On a GUID replacement this is the same wrapper: avoid subscribing twice.
            toVariableInstance.OnUpdateGUID -= UpdateGUID;
            toVariableInstance.OnRemoveInstance -= UnregisterPreviousVariable;
            toVariableInstance.OnUpdateGUID += UpdateGUID;
            toVariableInstance.OnRemoveInstance += UnregisterPreviousVariable;
            _guid = to;
        }

        private void UnregisterPreviousVariable()
        {
            if (isGuidSet) return;
            // if already had a GUID stored; a GUID that is no longer stored has nothing to unsubscribe
            if (!Blackboard.storage.TryGetContainerInstance(_guid, out var toVariableInstance)) return;

            toVariableInstance.OnUpdateGUID -= UpdateGUID;
            toVariableInstance.OnRemoveInstance -= UnregisterPreviousVariable;
        }

        // todo we could cache the graph's variable in the graph instead of recomputing that every time
        public string[] GetPossibleVariables() => ((GraphBase)graph).blackboard.GetVariableNames();

        public override object Run()
        {
            if (((GraphBase)graph).runtimeStorage.ContainsGuid(_guid))
            {
                return ((GraphBase)graph).runtimeStorage.GetFromGUID(_guid);
            }

            return ((GraphBase)graph).originalStorage.GetFromGUID(_guid);
        }
    }
}
