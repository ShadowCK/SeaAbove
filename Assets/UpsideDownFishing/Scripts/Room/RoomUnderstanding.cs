using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
#if ENABLE_PICO_XR_SDK
using ByteDance.PICO.XR;
#endif

namespace UpsideDownFishing
{
    /// <summary>
    /// Builds a <see cref="RoomModel"/> from PICO Scene Capture (Room Understanding):
    /// Ceiling / Floor polygons and furniture boxes. Falls back to a simulated room in the
    /// editor or when the user has not scanned a room.
    /// </summary>
    public class RoomUnderstanding : MonoBehaviour
    {
        public enum Status { Idle, Querying, WaitingForRoomScan, Ready }

        [Tooltip("Tracking-space root (XR Origin > Camera Offset). Anchor poses are relative to it.")]
        public Transform trackingSpace;
        public Camera head;
        [Tooltip("Force the simulated room even on device (for quick tests).")]
        public bool forceSimulatedRoom;
        public float queryTimeout = 8f;

        public Status CurrentStatus { get; private set; }
        public RoomModel Room { get; private set; }
        public event Action<RoomModel> RoomReady;

        /// <summary>What the player should be asked about the room (see <see cref="PromptNeeded"/>).</summary>
        public enum RoomPrompt
        {
            /// <summary>No room is stored: explain, then launch the system room scan (<see cref="BeginRoomScan"/>).</summary>
            ScanNeeded,
            /// <summary>No usable room (scan cancelled / failed / incomplete): a simulated room is running;
            /// offer a scan (<see cref="BeginRoomScan"/>) or keep it (<see cref="KeepSimulatedRoom"/>).</summary>
            ScanFailed,
        }
        /// <summary>Raised when the player has to decide about the room. Without a listener a needed scan starts directly.</summary>
        public event Action<RoomPrompt> PromptNeeded;
        /// <summary>True while a simulated room stands in for the real one on the device.</summary>
        public bool UsingSimulatedRoom => Room != null && !Room.fromSceneCapture;

        // the player chose the simulated room before: next time don't launch the system scan by itself, ask first
        const string PreferSimulatedKey = "udf.room.preferSimulated";
        static bool PreferSimulated
        {
            get { try { return PlayerPrefs.GetInt(PreferSimulatedKey, 0) == 1; } catch { return false; } }
            set { try { PlayerPrefs.SetInt(PreferSimulatedKey, value ? 1 : 0); PlayerPrefs.Save(); } catch { } }
        }
        /// <summary>Status line for the HUD, in the current language (the language can be picked after it was set).</summary>
        public string StatusMessage => Loc.T(m_StatusEn, m_StatusZh);
        string m_StatusEn = "", m_StatusZh;

        bool m_RoomScanRequested;   // reload the scene data when it changes (a scan was asked for)
        bool m_AskedForScan;        // the "scan your room" notice is up, waiting for the player
        bool m_ScanRunning;         // the system room scan is open
        bool m_ScanDone;            // the system room scan reported success: the next load must find a room

        IEnumerator Start()
        {
            yield return null; // let XR initialise
#if ENABLE_PICO_XR_SDK && !UNITY_EDITOR
            if (!forceSimulatedRoom)
            {
                PXR_Manager.EnableVideoSeeThrough = true;
                StartSceneCapture();
                float t = 0;
                // (while the spatial-data permission dialog is up, keep waiting: the player may take a while to answer)
                while (CurrentStatus != Status.Ready && (t < queryTimeout || m_WaitingForPermission) && t < PermissionWait + queryTimeout)
                { t += Time.deltaTime; yield return null; }
                if (CurrentStatus == Status.Ready) yield break;
                if (CurrentStatus == Status.WaitingForRoomScan) yield break; // resumes when the scan finishes
                Debug.LogWarning("[UDF] Scene capture timed out, using a simulated room.");
                yield return new WaitForSeconds(0.2f);
                FallBackToSimulated();
                yield break;
            }
#endif
            yield return new WaitForSeconds(0.2f);
            UseSimulatedRoom();
        }

        /// <summary>Device only: run a simulated room and ask the player whether to scan instead.</summary>
        void FallBackToSimulated()
        {
            if (!UsingSimulatedRoom) UseSimulatedRoom();
            CurrentStatus = Status.Ready;
            PromptNeeded?.Invoke(RoomPrompt.ScanFailed);
        }

        /// <summary>The player chose to keep playing in the simulated room.</summary>
        public void KeepSimulatedRoom()
        {
            m_AskedForScan = false;
            PreferSimulated = true;
            if (Room == null) UseSimulatedRoom();
        }

        void UseSimulatedRoom()
        {
            Vector3 headPos = head != null ? head.transform.position : Vector3.up * 1.6f;
            float floor = trackingSpace != null ? trackingSpace.position.y : 0f;
            var room = RoomModel.CreateSimulated(headPos, floor);
            // Keep the water reachable: ceiling roughly 1.0 m above the head.
            room.ceilingY = Mathf.Max(floor + 2.3f, headPos.y + 0.9f);
            Publish(room, "Simulated room");
        }

        void Publish(RoomModel room, string msg)
        {
            Geometry.MakeCCW(room.ceilingPolygon);
            // The same room can arrive twice (scene-capture start + anchor-update callback). Rebuilding the
            // whole sea for an identical room makes everything vanish for a frame, so ignore exact repeats.
            if (Room != null && SameRoom(Room, room)) { CurrentStatus = Status.Ready; return; }
            Room = room;
            CurrentStatus = Status.Ready;
            if (room.fromSceneCapture && PreferSimulated) PreferSimulated = false;   // a real room again: ask normally next time
            m_StatusEn = msg; m_StatusZh = null;
            Debug.Log($"[UDF] Room ready: {msg}, ceiling={room.ceilingY:F2} floor={room.floorY:F2} area={room.Area:F1}m², obstacles={room.obstacles.Count}");
            RoomReady?.Invoke(room);
        }

        static bool SameRoom(RoomModel a, RoomModel b)
        {
            if (a.fromSceneCapture != b.fromSceneCapture) return false;
            if (Mathf.Abs(a.ceilingY - b.ceilingY) > 0.02f || Mathf.Abs(a.floorY - b.floorY) > 0.02f) return false;
            if (a.ceilingPolygon.Count != b.ceilingPolygon.Count || a.obstacles.Count != b.obstacles.Count) return false;
            for (int i = 0; i < a.ceilingPolygon.Count; i++)
                if ((a.ceilingPolygon[i] - b.ceilingPolygon[i]).sqrMagnitude > 0.0004f) return false;
            for (int i = 0; i < a.obstacles.Count; i++)
                if ((a.obstacles[i].center - b.obstacles[i].center).sqrMagnitude > 0.0004f) return false;
            return true;
        }

#if ENABLE_PICO_XR_SDK
        bool m_Loading;

        void OnEnable() { PXR_Manager.SceneAnchorDataUpdated += OnSceneAnchorDataUpdated; }
        void OnDisable() { PXR_Manager.SceneAnchorDataUpdated -= OnSceneAnchorDataUpdated; }

        void OnSceneAnchorDataUpdated()
        {
            if (CurrentStatus != Status.Ready || m_RoomScanRequested) LoadSceneData();
        }

        async void StartSceneCapture()
        {
            CurrentStatus = Status.Querying;
            m_StatusEn = "Reading your room..."; m_StatusZh = "正在读取你的房间……";
            if (!await EnsureSceneProvider())
            {
                if (this != null) CurrentStatus = Status.Idle;
                return;
            }
            if (this == null) return;
            LoadSceneData();
        }

        const string SpatialDataPermission = "com.picovr.permission.SPATIAL_DATA";
        const float PermissionWait = 45f;
        bool m_WaitingForPermission;

        /// <summary>
        /// Makes sure the scene-capture provider runs. Its start asks for the spatial-data permission, and the SDK
        /// can report "denied" the moment the system dialog opens (before the player answers), so wait for the
        /// real answer and start again once it is granted. Without a running provider the room scan fails at once
        /// (ERROR_VALIDATION_FAILURE).
        /// </summary>
        async System.Threading.Tasks.Task<bool> EnsureSceneProvider()
        {
            if (PXR_MixedReality.GetSenseDataProviderState(PxrSenseDataProviderType.SceneCapture, out var state) == PxrResult.SUCCESS
                && state == PxrSenseDataProviderState.Running)
                return true;
            var r = await PXR_MixedReality.StartSenseDataProvider(PxrSenseDataProviderType.SceneCapture);
            if (r == PxrResult.SUCCESS) return true;
            Debug.LogWarning("[UDF] SceneCapture provider failed: " + r);
            if (r != PxrResult.ERROR_PERMISSION_INSUFFICIENT || this == null) return false;
#if UNITY_ANDROID
            m_WaitingForPermission = true;
            try
            {
                float waited = 0f;
                while (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(SpatialDataPermission) && waited < PermissionWait)
                {
                    await System.Threading.Tasks.Task.Delay(500);
                    if (this == null) return false;
                    waited += 0.5f;
                }
            }
            finally { m_WaitingForPermission = false; }
            if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(SpatialDataPermission))
            {
                Debug.LogWarning("[UDF] Spatial data permission not granted.");
                return false;
            }
            r = await PXR_MixedReality.StartSenseDataProvider(PxrSenseDataProviderType.SceneCapture);
            Debug.Log("[UDF] SceneCapture provider after permission: " + r);
            return r == PxrResult.SUCCESS;
#else
            return false;
#endif
        }

        async void LoadSceneData()
        {
            if (m_Loading) return;   // one query at a time: overlapping loads would publish the room twice
            m_Loading = true;
            (PxrResult result, List<ulong> anchorHandleList) result;
            try { result = await PXR_MixedReality.QuerySceneAnchorAsync((PxrSemanticLabel[])null); }
            finally { m_Loading = false; }
            if (this == null) return;
            if (result.result != PxrResult.SUCCESS)
            {
                Debug.LogWarning("[UDF] QuerySceneAnchor failed: " + result.result);
                return;
            }

            if (result.anchorHandleList.Count == 0)
            {
                if (m_AskedForScan || m_ScanRunning) return;
                if (m_ScanDone)
                {
                    // the scan finished but stored nothing usable
                    m_ScanDone = false;
                    m_RoomScanRequested = false;
                    FallBackToSimulated();
                    return;
                }
                if (CurrentStatus == Status.Ready) return;   // already running (simulated): the player was asked
                // No room has been scanned yet: explain first (the window), then launch the system room scan.
                CurrentStatus = Status.WaitingForRoomScan;
                m_StatusEn = "Please scan your room first"; m_StatusZh = "请先扫描你的房间";
                if (PreferSimulated) FallBackToSimulated();
                else if (PromptNeeded != null) { m_AskedForScan = true; PromptNeeded(RoomPrompt.ScanNeeded); }
                else BeginRoomScan();
                return;
            }

            var room = new RoomModel { fromSceneCapture = true };
            bool hasCeiling = false, hasFloor = false;
            float ceilingSum = 0; int ceilingCount = 0;

            foreach (ulong handle in result.anchorHandleList)
            {
                if (PXR_MixedReality.GetSceneSemanticLabel(handle, out var label) != PxrResult.SUCCESS) continue;
                if (PXR_MixedReality.LocateAnchor(handle, out var pos, out var rot) != PxrResult.SUCCESS) continue;
                pos = ToWorld(pos); rot = ToWorld(rot);

                switch (label)
                {
                    case PxrSemanticLabel.Ceiling:
                        if (PXR_MixedReality.GetScenePolygonData(handle, out var cv) == PxrResult.SUCCESS && cv.Length >= 3)
                        {
                            var world = PolygonToWorld(cv, pos, rot);
                            var poly = new List<Vector2>();
                            foreach (var w in world) { poly.Add(new Vector2(w.x, w.z)); ceilingSum += w.y; ceilingCount++; }
                            // keep the largest ceiling polygon
                            if (!hasCeiling || Mathf.Abs(Geometry.SignedArea(poly)) > Mathf.Abs(Geometry.SignedArea(room.ceilingPolygon)))
                            {
                                room.ceilingPolygon.Clear();
                                room.ceilingPolygon.AddRange(poly);
                            }
                            hasCeiling = true;
                        }
                        break;
                    case PxrSemanticLabel.Floor:
                        room.floorY = pos.y;
                        hasFloor = true;
                        if (!hasCeiling && PXR_MixedReality.GetScenePolygonData(handle, out var fv) == PxrResult.SUCCESS && fv.Length >= 3)
                        {
                            // Use the floor outline as a ceiling footprint until a ceiling is found.
                            room.ceilingPolygon.Clear();
                            foreach (var w in PolygonToWorld(fv, pos, rot)) room.ceilingPolygon.Add(new Vector2(w.x, w.z));
                        }
                        break;
                    case PxrSemanticLabel.Wall:
                    case PxrSemanticLabel.Door:
                    case PxrSemanticLabel.Window:
                    case PxrSemanticLabel.Opening:
                    case PxrSemanticLabel.WallArt:
                    case PxrSemanticLabel.VirtualWall:
                    case PxrSemanticLabel.Unknown:
                        break;
                    default:
                        if (PXR_MixedReality.GetSceneBox3DData(handle, out var bpos, out var brot, out var extent) == PxrResult.SUCCESS)
                        {
                            room.obstacles.Add(new RoomModel.Obstacle
                            {
                                label = label.ToString(),
                                center = pos + rot * bpos,
                                rotation = rot,
                                size = new Vector3(Mathf.Abs(extent.x), Mathf.Abs(extent.y), Mathf.Abs(extent.z)),
                            });
                        }
                        break;
                }
            }

            if (room.ceilingPolygon.Count < 3)
            {
                Debug.LogWarning("[UDF] No ceiling/floor polygon in scene data, using simulated room.");
                m_RoomScanRequested = false;
                m_ScanDone = false;
                FallBackToSimulated();
                return;
            }

            if (!hasFloor) room.floorY = trackingSpace != null ? trackingSpace.position.y : 0f;
            room.ceilingY = ceilingCount > 0 ? ceilingSum / ceilingCount : room.floorY + 2.6f;
            if (room.Height < 1.8f || room.Height > 6f) room.ceilingY = room.floorY + 2.6f; // sanity
            m_RoomScanRequested = false;
            m_ScanDone = false;
            Publish(room, hasCeiling ? "Ceiling detected" : "Using floor outline");
        }

        /// <summary>
        /// Polygon vertices are in the anchor's local 2D plane. The SDK documents them as XY of the
        /// anchor frame; if that yields a non-horizontal outline we fall back to the XZ interpretation.
        /// </summary>
        static List<Vector3> PolygonToWorld(Vector2[] verts, Vector3 pos, Quaternion rot)
        {
            var xy = new List<Vector3>();
            float minY = float.MaxValue, maxY = float.MinValue;
            foreach (var v in verts)
            {
                var w = pos + rot * new Vector3(v.x, v.y, 0);
                xy.Add(w); minY = Mathf.Min(minY, w.y); maxY = Mathf.Max(maxY, w.y);
            }
            if (maxY - minY < 0.25f) return xy;
            var xz = new List<Vector3>();
            foreach (var v in verts) xz.Add(pos + rot * new Vector3(v.x, 0, v.y));
            return xz;
        }
#endif

        Vector3 ToWorld(Vector3 p) => trackingSpace != null ? trackingSpace.TransformPoint(p) : p;
        Quaternion ToWorld(Quaternion q) => trackingSpace != null ? trackingSpace.rotation * q : q;

        /// <summary>Re-run detection (e.g. after the user rescans the room).</summary>
        public void Rescan() => BeginRoomScan();

        /// <summary>Launch the system room scan; on success the new room is loaded, otherwise the player is asked again.</summary>
        public void BeginRoomScan()
        {
#if ENABLE_PICO_XR_SDK && !UNITY_EDITOR
            if (m_ScanRunning) return;
            m_AskedForScan = false;
            m_RoomScanRequested = true;
            m_ScanRunning = true;
            if (CurrentStatus != Status.Ready) CurrentStatus = Status.WaitingForRoomScan;
            m_StatusEn = "Scanning your room..."; m_StatusZh = "正在扫描你的房间……";
            RoomScanAsync();
#else
            UseSimulatedRoom();
#endif
        }

#if ENABLE_PICO_XR_SDK
        async void RoomScanAsync()
        {
            // the provider must run first (it may never have started, e.g. the permission came late)
            bool wasRunning = PXR_MixedReality.GetSenseDataProviderState(PxrSenseDataProviderType.SceneCapture, out var state) == PxrResult.SUCCESS
                              && state == PxrSenseDataProviderState.Running;
            if (!wasRunning)
            {
                bool ok = await EnsureSceneProvider();
                if (this == null) return;
                if (!ok)
                {
                    m_ScanRunning = false;
                    m_RoomScanRequested = false;
                    if (Room == null || UsingSimulatedRoom) FallBackToSimulated();
                    return;
                }
                // a room may already be stored: use it instead of making the player scan again
                var stored = await PXR_MixedReality.QuerySceneAnchorAsync((PxrSemanticLabel[])null);
                if (this == null) return;
                if (stored.result == PxrResult.SUCCESS && stored.anchorHandleList.Count > 0)
                {
                    m_ScanRunning = false;
                    m_ScanDone = true;
                    LoadSceneData();
                    return;
                }
            }
            PxrResult scan;
            try { scan = await PXR_MixedReality.StartSceneCaptureAsync(); }
            finally { m_ScanRunning = false; }
            if (this == null) return;
            if (scan == PxrResult.SUCCESS) { m_ScanDone = true; LoadSceneData(); return; }
            Debug.LogWarning("[UDF] Room scan not completed: " + scan);
            m_RoomScanRequested = false;
            // keep a real room the player already has; only ask when there is none
            if (Room == null || UsingSimulatedRoom) FallBackToSimulated();
            else CurrentStatus = Status.Ready;
        }
#endif
    }
}
