using RiskOfMagic.Maps;
using UnityEditor;
using UnityEngine;

namespace RiskOfMagic.Editor
{
    /// <summary>CaveShape inspector: add nodes, carve the cave (mesh + terrain holes, optional NavMesh rebake), remove it.</summary>
    [CustomEditor(typeof(CaveShape))]
    public class CaveShapeEditor : UnityEditor.Editor
    {
        private const string RebakeKey = "RiskOfMagic.Cave.Rebake";

        [MenuItem("GameObject/Risk of Magic/Caverne", false, 10)]
        private static void Create(MenuCommand command)
        {
            var go = new GameObject("Cave");
            GameObjectUtility.SetParentAndAlign(go, command.context as GameObject);
            if (command.context == null && SceneView.lastActiveSceneView != null)
                go.transform.position = SceneView.lastActiveSceneView.pivot;
            var shape = go.AddComponent<CaveShape>();
            Undo.RegisterCreatedObjectUndo(go, "Créer une caverne");
            AddNode(shape, null);
            AddNode(shape, null);
            Selection.activeGameObject = go;
        }

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var shape = (CaveShape)target;
            EditorGUILayout.Space();
            EditorGUILayout.HelpBox(
                "Les CaveNode enfants tracent la caverne (axe du tunnel, rayon), reliés dans l'ordre de la hiérarchie. " +
                "Gros nœud = salle ; nœud sans sol plat = puits. Une branche part du nœud « branchFrom ». " +
                "Place l'objet sous la racine Level de la carte.",
                MessageType.None);
            NodeList(shape);
            if (GUILayout.Button("Ajouter un nœud au bout"))
            {
                Selection.activeGameObject = AddNode(shape, null).gameObject;
                GUIUtility.ExitGUI();
            }
            CarveButtons(shape);
            if (shape.carvedMesh != null)
                EditorGUILayout.LabelField($"Maillage : {AssetDatabase.GetAssetPath(shape.carvedMesh)}", EditorStyles.miniLabel);
        }

        /// <summary>Every node with its radius, editable here (also with the scene handles).</summary>
        private static void NodeList(CaveShape shape)
        {
            var nodes = shape.Nodes;
            if (nodes.Length == 0)
                return;
            EditorGUILayout.LabelField("Rayon des nœuds", EditorStyles.boldLabel);
            foreach (var node in nodes)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(node.name, EditorStyles.miniButton, GUILayout.Width(110f)))
                    {
                        Selection.activeGameObject = node.gameObject;
                        GUIUtility.ExitGUI();
                    }
                    EditorGUI.BeginChangeCheck();
                    float r = EditorGUILayout.Slider(node.radius, 0.5f, 20f);
                    if (EditorGUI.EndChangeCheck())
                    {
                        Undo.RecordObject(node, "Rayon du nœud");
                        node.radius = Mathf.Max(0.5f, r);
                        EditorUtility.SetDirty(node);
                    }
                }
            }
        }

        private void OnSceneGUI()
        {
            foreach (var node in ((CaveShape)target).Nodes)
                RadiusHandle(node);
        }

        /// <summary>Scene handle dragging the node's radius (sphere edges), with its value as label.</summary>
        internal static void RadiusHandle(CaveNode node)
        {
            var pos = node.transform.position;
            Handles.color = new Color(1f, 0.6f, 0.2f, 1f);
            EditorGUI.BeginChangeCheck();
            float r = Handles.RadiusHandle(Quaternion.identity, pos, node.radius);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(node, "Rayon du nœud");
                node.radius = Mathf.Max(0.5f, r);
                EditorUtility.SetDirty(node);
            }
            Handles.Label(pos + Vector3.up * (node.radius + 0.4f), $"{node.name}  r = {node.radius:0.0}", EditorStyles.whiteMiniLabel);
        }

        internal static void CarveButtons(CaveShape shape)
        {
            EditorGUILayout.Space();
            bool rebake = EditorPrefs.GetBool(RebakeKey, true);
            bool newRebake = EditorGUILayout.ToggleLeft("Refaire le NavMesh et sauvegarder la scène après", rebake);
            if (newRebake != rebake)
                EditorPrefs.SetBool(RebakeKey, newRebake);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUI.backgroundColor = new Color(1f, 0.75f, 0.45f);
                bool carve = GUILayout.Button("Creuser la caverne", GUILayout.Height(30f));
                GUI.backgroundColor = Color.white;
                bool remove = GUILayout.Button("Retirer", GUILayout.Height(30f), GUILayout.Width(80f));
                if (carve)
                {
                    if (CaveCarver.Carve(shape) && newRebake)
                        MapTools.RebakeOpenMap();
                    GUIUtility.ExitGUI();
                }
                if (remove)
                {
                    CaveCarver.Remove(shape);
                    if (newRebake)
                        MapTools.RebakeOpenMap();
                    GUIUtility.ExitGUI();
                }
            }
        }

        /// <summary>
        /// New node. after = null: at the end of the hierarchy, continuing the last node. Else inserted right after it
        /// (same chain), continuing its direction.
        /// </summary>
        internal static CaveNode AddNode(CaveShape shape, CaveNode after)
        {
            var nodes = shape.Nodes;
            int index = after == null ? nodes.Length - 1 : System.Array.IndexOf(nodes, after);
            var go = new GameObject($"Node_{nodes.Length}");
            Undo.RegisterCreatedObjectUndo(go, "Ajouter un nœud");
            go.transform.SetParent(after != null ? after.transform.parent : shape.transform, false);
            if (after != null)
                go.transform.SetSiblingIndex(after.transform.GetSiblingIndex() + 1);
            var node = go.AddComponent<CaveNode>();
            if (index < 0)
                go.transform.localPosition = Vector3.zero;
            else
            {
                var last = nodes[index];
                var previous = index > 0 && !last.startsNewBranch ? nodes[index - 1] : last.startsNewBranch ? last.branchFrom : null;
                var dir = previous != null ? last.transform.position - previous.transform.position : shape.transform.forward;
                dir.y = 0f;
                dir = dir.sqrMagnitude > 0.01f ? dir.normalized : shape.transform.forward;
                go.transform.position = last.transform.position + dir * Mathf.Max(6f, last.radius * 2f);
                node.radius = Mathf.Min(last.radius, 4f);
                node.flatFloor = last.flatFloor;
                node.floorDepth = last.floorDepth;
            }
            return node;
        }
    }

    /// <summary>CaveNode inspector: next node, branch from here, and the cave's carve buttons.</summary>
    [CustomEditor(typeof(CaveNode)), CanEditMultipleObjects]
    public class CaveNodeEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            if (targets.Length != 1)
                return;
            var node = (CaveNode)target;
            var shape = node.GetComponentInParent<CaveShape>();
            if (shape == null)
            {
                EditorGUILayout.HelpBox("Ce nœud doit être sous un objet CaveShape.", MessageType.Warning);
                return;
            }
            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Nœud suivant"))
                {
                    Selection.activeGameObject = CaveShapeEditor.AddNode(shape, node).gameObject;
                    GUIUtility.ExitGUI();
                }
                if (GUILayout.Button("Branche depuis ce nœud"))
                {
                    var branch = CaveShapeEditor.AddNode(shape, null);
                    Undo.RecordObject(branch, "Branche");
                    branch.startsNewBranch = true;
                    branch.branchFrom = node;
                    branch.radius = Mathf.Min(node.radius, 3.2f);
                    branch.transform.position = node.transform.position + Vector3.right * (node.radius + 6f);
                    Selection.activeGameObject = branch.gameObject;
                    GUIUtility.ExitGUI();
                }
            }
            CaveShapeEditor.CarveButtons(shape);
        }

        private void OnSceneGUI() => CaveShapeEditor.RadiusHandle((CaveNode)target);
    }
}
