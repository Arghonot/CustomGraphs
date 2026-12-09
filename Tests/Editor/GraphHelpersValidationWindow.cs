using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace GraphHelpers.Tests
{
    /// <summary>Tools > GraphHelpers > Validation: runs a test group or the complete suite and lists each test.</summary>
    public class GraphHelpersValidationWindow : EditorWindow
    {
        private int _selection;
        private GraphHelpersValidationReport _report;
        private Vector2 _scroll;
        private bool _runRequested;

        [MenuItem("Tools/GraphHelpers/Validation")]
        public static void Open()
        {
            GetWindow<GraphHelpersValidationWindow>("GraphHelpers Validation");
        }

        private void OnGUI()
        {
            string[] selections = GraphHelpersValidation.Selections;

            using (new EditorGUILayout.HorizontalScope())
            {
                _selection = EditorGUILayout.Popup("Test group", Mathf.Clamp(_selection, 0, selections.Length - 1), selections);

                using (new EditorGUI.DisabledScope(_runRequested || EditorApplication.isPlayingOrWillChangePlaymode))
                {
                    if (GUILayout.Button("Run", GUILayout.Width(80)))
                    {
                        // Run outside OnGUI: the run is synchronous and creates and deletes assets.
                        _runRequested = true;
                        string group = selections[_selection];
                        EditorApplication.delayCall += () => RunGroup(group);
                    }
                }
            }

            if (_report == null)
            {
                EditorGUILayout.HelpBox("Runs the same Edit Mode tests as batch validation (GraphHelpers.Editor.Tests).", MessageType.Info);
                return;
            }

            EditorGUILayout.HelpBox(
                $"[{_report.Group}] {(_report.Succeeded ? "PASSED" : "FAILED")}: {_report.Results.Count} tests, {_report.Passed} passed, {_report.Failed} failed, {_report.Skipped} skipped, {_report.Inconclusive} inconclusive.",
                _report.Succeeded ? MessageType.Info : MessageType.Error);

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            foreach (var result in _report.Results)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    var previous = GUI.color;
                    GUI.color = ColorFor(result.Status);
                    GUILayout.Label(result.Status.ToString(), GUILayout.Width(90));
                    GUI.color = previous;
                    GUILayout.Label($"{result.Duration * 1000.0:F1} ms", GUILayout.Width(80));
                    EditorGUILayout.SelectableLabel(result.FullName, GUILayout.Height(EditorGUIUtility.singleLineHeight));
                }

                if (result.Status != TestStatus.Passed && !string.IsNullOrEmpty(result.Message))
                {
                    string details = result.Status == TestStatus.Failed && !string.IsNullOrEmpty(result.StackTrace)
                        ? result.Message.Trim() + "\n" + result.StackTrace.Trim()
                        : result.Message.Trim();
                    EditorGUILayout.HelpBox(details, result.Status == TestStatus.Failed ? MessageType.Error : MessageType.Warning);
                }
            }
            EditorGUILayout.EndScrollView();
        }

        private void RunGroup(string group)
        {
            try
            {
                _report = GraphHelpersValidation.Run(group);
                Debug.Log(_report.Format());
            }
            finally
            {
                _runRequested = false;
                Repaint();
            }
        }

        private static Color ColorFor(TestStatus status)
        {
            switch (status)
            {
                case TestStatus.Passed: return new Color(0.4f, 0.9f, 0.4f);
                case TestStatus.Failed: return new Color(1f, 0.4f, 0.4f);
                default: return new Color(1f, 0.85f, 0.3f);
            }
        }
    }
}
