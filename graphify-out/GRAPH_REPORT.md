# Graph Report - GraphHelpers  (2026-12-09)

## Corpus Check
- 36 files · ~5,166 words
- Verdict: corpus is large enough that graph structure adds value.

## Summary
- 366 nodes · 565 edges · 17 communities
- Extraction: 100% EXTRACTED · 0% INFERRED · 0% AMBIGUOUS
- Token cost: 0 input · 0 output

## Graph Freshness
- Built from commit: `98b44150`
- Run `git rev-parse HEAD` and compare to check if the graph is stale.
- Run `graphify update .` after code changes (no API cost).

## Community Hubs (Navigation)
- [[_COMMUNITY_Community 0|Community 0]]
- [[_COMMUNITY_Community 1|Community 1]]
- [[_COMMUNITY_Community 2|Community 2]]
- [[_COMMUNITY_Community 3|Community 3]]
- [[_COMMUNITY_Community 4|Community 4]]
- [[_COMMUNITY_Community 5|Community 5]]
- [[_COMMUNITY_Community 6|Community 6]]
- [[_COMMUNITY_Community 7|Community 7]]
- [[_COMMUNITY_Community 8|Community 8]]
- [[_COMMUNITY_Community 9|Community 9]]
- [[_COMMUNITY_Community 10|Community 10]]
- [[_COMMUNITY_Community 11|Community 11]]
- [[_COMMUNITY_Community 12|Community 12]]
- [[_COMMUNITY_Community 13|Community 13]]
- [[_COMMUNITY_Community 14|Community 14]]
- [[_COMMUNITY_Community 15|Community 15]]
- [[_COMMUNITY_Community 16|Community 16]]

## God Nodes (most connected - your core abstractions)
1. `GraphVariables` - 67 edges
2. `VariableStorage` - 21 edges
3. `GraphBase` - 18 edges
4. `Blackboard` - 17 edges
5. `VariableStorageRoot` - 17 edges
6. `BlackBoardVariable` - 14 edges
7. `SubGraphMaster` - 13 edges
8. `BlackBoardEditor` - 12 edges
9. `GraphVariableStoragePropertyDrawer` - 12 edges
10. `NodeBase` - 12 edges

## Surprising Connections (you probably didn't know these)
- `BoolNode` --inherits--> `ConstantNode`  [EXTRACTED]
  Script/InputNodes/BoolNode.cs → Script/InputNodes/ConstantNode.cs
- `ConstantNode` --inherits--> `Leaf`  [EXTRACTED]
  Script/InputNodes/ConstantNode.cs → Script/Nodes/Base/Leaf.cs
- `DoubleNode` --inherits--> `ConstantNode`  [EXTRACTED]
  Script/InputNodes/DoubleNode.cs → Script/InputNodes/ConstantNode.cs
- `IntNode` --inherits--> `ConstantNode`  [EXTRACTED]
  Script/InputNodes/IntNode.cs → Script/InputNodes/ConstantNode.cs
- `GraphBase` --references--> `RootBase`  [EXTRACTED]
  Script/Inspector/GraphBase.cs → Script/Nodes/Base/Root.cs

## Import Cycles
- None detected.

## Communities (17 total, 0 thin omitted)

### Community 0 - "Community 0"
Cohesion: 0.08
Nodes (10): IEnumerable, IList, List, ContextMenu, Dictionary, string, T, Type (+2 more)

### Community 1 - "Community 1"
Cohesion: 0.10
Nodes (24): Attribute, GameObject, NavMeshAgent, Quaternion, AnimationCurveVariable, BoolVariable, AnimationCurve, T (+16 more)

### Community 2 - "Community 2"
Cohesion: 0.10
Nodes (10): BlackBoardEditor, int, string, Type, GraphEditor, Blackboard, ContextMenu, int (+2 more)

### Community 3 - "Community 3"
Cohesion: 0.09
Nodes (13): NodeGraphEditor, Object, Node, NodePort, Texture2D, Type, CustomGraph, GraphBaseEditor (+5 more)

### Community 4 - "Community 4"
Cohesion: 0.14
Nodes (11): GenericMenu, BlackboardableVariableDrawer, GUIContent, Rect, SerializedProperty, Type, Branch, CustomGraph (+3 more)

### Community 5 - "Community 5"
Cohesion: 0.09
Nodes (13): Node, NodeEditor, GraphHelpers.Editor, NodeBaseEditor, GraphEditor, RootIntEditor, GraphEditor, SubGraphEditor (+5 more)

### Community 6 - "Community 6"
Cohesion: 0.09
Nodes (14): string, CustomGraph, StringNode, CustomGraph, Leaf, double, CustomGraph, Divide (+6 more)

### Community 7 - "Community 7"
Cohesion: 0.18
Nodes (12): float, PropertyDrawer, GUIContent, IEnumerable, int, Rect, SerializedProperty, string (+4 more)

### Community 8 - "Community 8"
Cohesion: 0.13
Nodes (10): ISerializationCallbackReceiver, NodeGraph, bool, Node, Type, CustomGraph, GraphBase, Type (+2 more)

### Community 9 - "Community 9"
Cohesion: 0.13
Nodes (7): BlackBoardVariableEditor, int, GraphEditor, BlackBoardVariable, int, string, CustomGraph

### Community 10 - "Community 10"
Cohesion: 0.11
Nodes (12): AnimationCurveNode, AnimationCurve, CustomGraph, BoolNode, CustomGraph, ConstantNode, T, CustomGraph (+4 more)

### Community 11 - "Community 11"
Cohesion: 0.19
Nodes (5): ContextMenu, string, CustomGraph, SubGraphMaster, SubGraphNode

### Community 12 - "Community 12"
Cohesion: 0.15
Nodes (8): ColorProfile, string, T, CustomGraph, Root, RootBase, CustomGraph, RootInt

### Community 13 - "Community 13"
Cohesion: 0.15
Nodes (5): Action, ICloneable, IEnumerator, string, VariableStorageRoot

### Community 14 - "Community 14"
Cohesion: 0.22
Nodes (12): PlayModeStateChange, ClearCache(), Dictionary, Type, CustomGraph, FormatNiceName(), GetFormattedName(), GetTextAfterLastDot() (+4 more)

### Community 15 - "Community 15"
Cohesion: 0.29
Nodes (5): PropertyAttribute, CustomGraph, HideFromNodeMenu, BlackboardableVariableAttribute, CustomGraph

### Community 16 - "Community 16"
Cohesion: 0.33
Nodes (5): bool, int, string, ScriptableObjectExemple, ScriptableObject

## Knowledge Gaps
- **34 isolated node(s):** `CustomGraph`, `GraphEditor`, `GraphEditor`, `CustomGraph`, `CustomGraph` (+29 more)
  These have ≤1 connection - possible missing edges or undocumented components.

## Suggested Questions
_Questions this graph is uniquely positioned to answer:_

- **Why does `GraphVariables` connect `Community 0` to `Community 2`, `Community 4`, `Community 8`, `Community 11`, `Community 13`?**
  _High betweenness centrality (0.355) - this node is a cross-community bridge._
- **Why does `NodeBase` connect `Community 4` to `Community 5`, `Community 6`, `Community 9`, `Community 11`, `Community 12`?**
  _High betweenness centrality (0.300) - this node is a cross-community bridge._
- **Why does `VariableStorageRoot` connect `Community 13` to `Community 0`, `Community 1`, `Community 2`?**
  _High betweenness centrality (0.175) - this node is a cross-community bridge._
- **What connects `CustomGraph`, `GraphEditor`, `GraphEditor` to the rest of the system?**
  _34 weakly-connected nodes found - possible documentation gaps or missing edges._
- **Should `Community 0` be split into smaller, more focused modules?**
  _Cohesion score 0.08090117767537122 - nodes in this community are weakly interconnected._
- **Should `Community 1` be split into smaller, more focused modules?**
  _Cohesion score 0.0967741935483871 - nodes in this community are weakly interconnected._
- **Should `Community 2` be split into smaller, more focused modules?**
  _Cohesion score 0.09686609686609686 - nodes in this community are weakly interconnected._