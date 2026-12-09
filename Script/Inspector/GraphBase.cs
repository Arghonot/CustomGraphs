using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using XNode;

namespace CustomGraph
{
    public class GraphBase : NodeGraph, ISerializationCallbackReceiver
    {
        [HideInInspector] public Blackboard blackboard;
        public GraphVariables originalStorage = new GraphVariables();
        [HideInInspector] public GraphVariables runtimeStorage;
        [HideInInspector] public bool CanRun;
        [HideInInspector] public RootBase rootNode;

        public virtual Type GetRootNodeType() => typeof(RootBase);

        public virtual void Initialize()
        {
            CreateBlackboard();
            CreateRoot();
        }

        public virtual Node CreateBlackboard()
        {
            if (blackboard == null) blackboard = CreateNode(typeof(Blackboard)) as Blackboard;
            return blackboard;
        }

        public virtual Node CreateRoot()
        {
            var type = GetRootNodeType();
            if (rootNode == null && ContainsNodeOfType(type) != null) rootNode = ContainsNodeOfType(type) as RootBase;
            else if (rootNode == null)
                rootNode = CreateNode(GetRootNodeType()) as RootBase;
            return rootNode;
        }

        public virtual object Run(GraphVariables newstorage = null)
        {
            if (newstorage != null) runtimeStorage = newstorage;
            else
                runtimeStorage = originalStorage.CreateDeepCopy();
            return rootNode.GetValue((rootNode).Ports.First());
        }

        private object CreateNode(Type type)
        {
            Node node = AddNode(type);

            if (node == null) return null;
            node.position = new Vector2(500, 150);
            return node;
        }

        public Node ContainsNodeOfType(Type type)
        {
            foreach (var node in nodes)
            {
                if (node.GetType() == type) return node;
            }
            return null;
        }

        protected virtual void OnEnable()
        {
            ReportStorageIntegrity();
        }

        // Logs malformed serialized variables (null entries, missing or duplicate GUIDs, incompatible
        // wrappers) with this graph asset as context. The entries themselves are left untouched.
        public int ReportStorageIntegrity()
        {
            int issues = 0;

            if (originalStorage != null)
                issues += originalStorage.ReportIntegrityIssues(this, $"Graph '{name}' originalStorage");

            if (blackboard != null && blackboard.storage != null && !ReferenceEquals(blackboard.storage, originalStorage))
                issues += blackboard.storage.ReportIntegrityIssues(this, $"Graph '{name}' blackboard storage");

            return issues;
        }

        public virtual void OnAfterDeserialize() { }

        public virtual void OnBeforeSerialize()
        {
            if (blackboard != null && originalStorage != null)
            {
                blackboard.storage = originalStorage;
            }
        }
    }
}