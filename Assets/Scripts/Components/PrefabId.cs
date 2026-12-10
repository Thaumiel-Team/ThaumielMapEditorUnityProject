using UnityEngine;

namespace Assets.Scripts.Components
{
    public class PrefabId : MonoBehaviour
    {
        [SerializeField]
        private string prefabName;
        public string PrefabName => prefabName;

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (UnityEditor.PrefabUtility.IsPartOfPrefabAsset(this) && prefabName != gameObject.name)
            {
                prefabName = gameObject.name;
                UnityEditor.EditorUtility.SetDirty(this);
            }
        }
#endif
    }
}