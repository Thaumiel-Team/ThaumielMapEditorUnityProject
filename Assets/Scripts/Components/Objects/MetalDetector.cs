using System;
using System.Collections.Generic;
using Assets.Scripts.Enums;
using Assets.Scripts.Yaml;
using UnityEditor;
using UnityEngine;

namespace Assets.Scripts.Components.Objects
{
    public class MetalDetector : ObjectBase
    {
        public Vector3 Bounds;

        public ItemFlags ItemTriggers = ItemFlags.Metal;

        public List<Team> TriggerTeams;

        public List<RoleTypeId> TriggerRoles;

        public bool TriggerOnDisguisedRoles = true;

        public bool TriggerOnAmmo = true;

        public override ObjectType ObjectType => ObjectType.MetalDetector;

#if UNITY_EDITOR
        private void OnDrawGizmos()
        {
            Matrix4x4 matrix = Matrix4x4.TRS(transform.position, transform.rotation, transform.lossyScale);
            if (IsSelfOrChildSelected())
            {
                Gizmos.color = ColorHelper.GetColor(this);
                Gizmos.matrix = matrix;
                Gizmos.DrawWireCube(Vector3.zero, Bounds);
                DrawEdgeLabel(matrix);
            }
        }

        private bool IsSelfOrChildSelected()
        {
            foreach (GameObject go in Selection.gameObjects)
            {
                if (go.transform.IsChildOf(transform))
                    return true;
            }

            return false;
        }
        
        private static GUIStyle _labelStyle;

        private void DrawEdgeLabel(Matrix4x4 matrix)
        {
            SceneView sceneView = SceneView.currentDrawingSceneView;
            if (sceneView == null || sceneView.camera == null)
                return;

            Camera cam = sceneView.camera;

            _labelStyle ??= new GUIStyle(GUI.skin.label)
            {
                fontStyle = FontStyle.Bold,
                normal = { textColor = ColorHelper.GetColor(this) }
            };

            Vector3 half = Bounds * 0.5f;
            Vector3 Corner(int i) => new(
                (i & 1) == 0 ? -half.x : half.x,
                (i & 2) == 0 ? -half.y : half.y,
                (i & 4) == 0 ? -half.z : half.z
            );

            const int steps = 16;
            float bestDist = float.MaxValue;
            Vector3 bestPoint = default;
            bool found = false;

            for (int i = 0; i < 8; i++)
            {
                foreach (int bit in new[] { 1, 2, 4 })
                {
                    if ((i & bit) != 0)
                        continue;

                    int j = i | bit;

                    for (int s = 0; s <= steps; s++)
                    {
                        Vector3 world = matrix.MultiplyPoint3x4(Vector3.Lerp(Corner(i), Corner(j), s / (float)steps));
                        Vector3 vp = cam.WorldToViewportPoint(world);

                        if (vp.z <= 0f || vp.x < 0.05f || vp.x > 0.85f || vp.y < 0.05f || vp.y > 0.95f)
                            continue;

                        float dist = ((Vector2)vp - new Vector2(0.5f, 0.5f)).sqrMagnitude;
                        if (dist < bestDist)
                        {
                            bestDist = dist;
                            bestPoint = world;
                            found = true;
                        }
                    }
                }
            }

            if (found)
                Handles.Label(bestPoint, $"{name}", _labelStyle);
        }
#endif

        public override void Compile(Transform root)
        {
            base.Compile(root);
            Scale = Vector3.Scale(Scale, Bounds);
            Properties = new()
            {
                ["ItemTriggers"] = ItemTriggers,
                ["TriggerTeams"] = TriggerTeams,
                ["TriggerRoles"] = TriggerRoles,
                ["TriggerOnDisguisedRoles"] = TriggerOnDisguisedRoles,
                ["TriggerOnAmmo"] = TriggerOnAmmo
            };
        }

        public override void Decompile(Transform root)
        {
            base.Decompile(root);

            ItemTriggers = Properties.TryGetValue("ItemTriggers", out object flags) ? YamlHelpers.ParseEnum<ItemFlags>(flags) : ItemFlags.Metal;
            TriggerTeams = Properties.TryGetValue("TriggerTeams", out object teams) ? YamlHelpers.ParseObject<List<Team>>(teams) : new();
            TriggerRoles = Properties.TryGetValue("TriggerRoles", out object roles) ? YamlHelpers.ParseObject<List<RoleTypeId>>(roles) : new();
            TriggerOnDisguisedRoles = Properties.TryGetValue("TriggerOnDisguisedRoles", out object trigger) && Convert.ToBoolean(trigger);
            TriggerOnAmmo = Properties.TryGetValue("TriggerOnAmmo", out object ammo) && Convert.ToBoolean(ammo);
        }
    }
}