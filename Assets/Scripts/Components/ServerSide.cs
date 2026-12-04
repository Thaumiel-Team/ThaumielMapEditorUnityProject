#if UNITY_EDITOR
using System;
using Assets.Scripts.Components.Objects;
using UnityEngine;

namespace Assets.Scripts.Components
{
    public class ServerSide : MonoBehaviour
    {
        public Type[] serveronly = new Type[]
        {
            typeof(WorkstationObject),
            typeof(WaypointObject),
            typeof(TeleporterObject),
            typeof(SpeakerObject),
            typeof(RagdollSpawner),
            typeof(PlayerSpawnPointObject),
            typeof(PickupObject),
            typeof(LockerObject),
            typeof(InteractableObject),
            typeof(DoorObject),
            typeof(CapyBaraObject),
            typeof(CameraObject),
        };

        private void OnValidate()
        {
            foreach (Type type in serveronly)
            {
                if (gameObject.TryGetComponent(type, out _))
                {
                    Debug.LogWarning($"Destroyed ServerSide component on {gameObject.name} due to it being server side only.");
                    DestroyImmediate(this);
                }
            }
        }
    }
}
#endif