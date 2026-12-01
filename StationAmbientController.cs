using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

namespace AtmoStationSoundMod
{
    /// <summary>
    /// Plays ambient background audio clips when the player/camera is at or near a major passenger station.
    /// </summary>
    public class StationAmbientController : MonoBehaviour
    {
        private struct Segment
        {
            public Vector3 A;
            public Vector3 B;
        }

        private class MajorStation
        {
            public int StationNumber;
            public List<Segment> Segments = new List<Segment>();
            public Vector3 Center;
            public float ApproxRadius;
        }

        private readonly List<AudioClip> clips = new List<AudioClip>();
        private readonly List<MajorStation> majorStations = new List<MajorStation>();

        private AudioSource audioSource;
        private PathAnalizer cachedPathAnalizer;
        private AudioListener cachedListener;

        private bool clipsLoaded;
        private int lastClipIndex = -1;
        private float currentFadeVolume;
        private float nextClipTimer;
        private bool pausedByTimeScale;
        private int currentStationNumber = -1;

        private void Awake()
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.loop = false;
            audioSource.spatialBlend = 0f;
            audioSource.volume = 0f;
            audioSource.ignoreListenerPause = false;

            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void Start()
        {
            StartCoroutine(LoadAudioClips());
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            foreach (AudioClip clip in clips)
            {
                if (clip != null) Destroy(clip);
            }
            clips.Clear();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            cachedPathAnalizer = null;
            cachedListener = null;
            majorStations.Clear();
            currentStationNumber = -1;
            currentFadeVolume = 0f;
            nextClipTimer = 0f;
            if (audioSource != null && audioSource.isPlaying)
            {
                audioSource.Stop();
            }
        }

        private IEnumerator LoadAudioClips()
        {
            string folder = ResolveSoundFolder();
            if (!Directory.Exists(folder))
            {
                Plugin.Log.LogWarning($"Sound folder not found: {folder}");
                yield break;
            }

            string[] files = Directory.GetFiles(folder);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);

            foreach (string file in files)
            {
                AudioType audioType = GetAudioType(file);
                if (audioType == AudioType.UNKNOWN) continue;

                string uri = new Uri(file).AbsoluteUri;
                using (UnityWebRequest req = UnityWebRequestMultimedia.GetAudioClip(uri, audioType))
                {
                    yield return req.SendWebRequest();

                    if (req.result != UnityWebRequest.Result.Success)
                    {
                        Plugin.Log.LogWarning($"Failed to load '{Path.GetFileName(file)}': {req.error}");
                        continue;
                    }

                    AudioClip clip = DownloadHandlerAudioClip.GetContent(req);
                    if (clip == null || clip.length <= 0.05f)
                    {
                        Plugin.Log.LogWarning($"Empty or invalid audio clip: '{Path.GetFileName(file)}'");
                        if (clip != null) Destroy(clip);
                        continue;
                    }

                    clip.name = Path.GetFileName(file);
                    clips.Add(clip);

                    if (Plugin.Verbose.Value)
                    {
                        Plugin.Log.LogInfo($"Loaded clip '{clip.name}' ({clip.length:F1}s)");
                    }
                }
            }

            clipsLoaded = true;
            Plugin.Log.LogInfo($"Loaded {clips.Count} station ambient audio clip(s) from '{folder}'.");
        }

        private static string ResolveSoundFolder()
        {
            string configured = Plugin.SoundFolder.Value;
            if (string.IsNullOrWhiteSpace(configured)) configured = "AtmoStationSound";
            if (Path.IsPathRooted(configured)) return configured;

            // Application.dataPath is "<GameRoot>/Electric Trains_Data"
            string gameRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            return Path.Combine(gameRoot, configured);
        }

        private static AudioType GetAudioType(string path)
        {
            string ext = Path.GetExtension(path);
            if (string.IsNullOrEmpty(ext)) return AudioType.UNKNOWN;

            switch (ext.ToLowerInvariant())
            {
                case ".wav": return AudioType.WAV;
                case ".mp3": return AudioType.MPEG;
                case ".ogg": return AudioType.OGGVORBIS;
                default: return AudioType.UNKNOWN;
            }
        }

        private void Update()
        {
            if (!Plugin.Enabled.Value || !clipsLoaded || clips.Count == 0)
            {
                if (audioSource.isPlaying) audioSource.Stop();
                return;
            }

            if (Time.timeScale <= 0.001f)
            {
                if (audioSource.isPlaying)
                {
                    audioSource.Pause();
                    pausedByTimeScale = true;
                }
                return;
            }

            if (pausedByTimeScale)
            {
                pausedByTimeScale = false;
                audioSource.UnPause();
            }

            if (!EnsureStationsCached())
            {
                FadeOutAndStop();
                return;
            }

            if (!TryGetListenerPosition(out Vector3 listenerPos))
            {
                FadeOutAndStop();
                return;
            }

            FindNearestStation(listenerPos, out int nearestStation, out float nearestDist);

            float maxDist = Mathf.Max(10f, Plugin.MaxDistance.Value);
            float fullDist = Mathf.Clamp(Plugin.FullVolumeDistance.Value, 0f, maxDist - 1f);

            float targetFactor = 0f;
            if (nearestStation >= 0 && nearestDist < maxDist)
            {
                targetFactor = nearestDist <= fullDist
                    ? 1f
                    : 1f - Mathf.Clamp01((nearestDist - fullDist) / (maxDist - fullDist));
            }

            if (nearestStation != currentStationNumber)
            {
                if (Plugin.Verbose.Value)
                {
                    if (nearestStation >= 0 && targetFactor > 0f)
                        Plugin.Log.LogInfo($"Entered major station #{nearestStation} (dist={nearestDist:F1}m)");
                    else if (currentStationNumber >= 0)
                        Plugin.Log.LogInfo($"Left major station #{currentStationNumber}");
                }
                currentStationNumber = targetFactor > 0f ? nearestStation : -1;
            }

            float targetVolume = targetFactor * Mathf.Clamp01(Plugin.Volume.Value);
            float fadeStep = Mathf.Max(0.1f, Plugin.FadeSpeed.Value) * Time.deltaTime;
            currentFadeVolume = Mathf.MoveTowards(currentFadeVolume, targetVolume, fadeStep);
            audioSource.volume = currentFadeVolume;

            if (targetFactor > 0f || currentFadeVolume > 0.005f)
            {
                UpdatePlaylist(targetFactor > 0f);
            }
            else if (audioSource.isPlaying)
            {
                audioSource.Stop();
                nextClipTimer = 0f;
            }
        }

        private void FadeOutAndStop()
        {
            if (currentFadeVolume > 0f)
            {
                float fadeStep = Mathf.Max(0.1f, Plugin.FadeSpeed.Value) * Time.deltaTime;
                currentFadeVolume = Mathf.MoveTowards(currentFadeVolume, 0f, fadeStep);
                audioSource.volume = currentFadeVolume;
            }
            if (currentFadeVolume <= 0.001f && audioSource.isPlaying)
            {
                audioSource.Stop();
            }
        }

        private void UpdatePlaylist(bool inStationRange)
        {
            if (audioSource.isPlaying) return;

            if (!inStationRange) return;

            if (nextClipTimer > 0f)
            {
                nextClipTimer -= Time.deltaTime;
                return;
            }

            int index = PickNextClipIndex();
            audioSource.clip = clips[index];
            audioSource.Play();

            float minPause = Mathf.Max(0f, Plugin.MinPauseSeconds.Value);
            float maxPause = Mathf.Max(minPause, Plugin.MaxPauseSeconds.Value);
            nextClipTimer = UnityEngine.Random.Range(minPause, maxPause);

            if (Plugin.Verbose.Value)
            {
                Plugin.Log.LogInfo($"Playing '{audioSource.clip.name}' at station #{currentStationNumber}");
            }
        }

        private int PickNextClipIndex()
        {
            if (clips.Count == 1) return 0;

            int idx = UnityEngine.Random.Range(0, clips.Count);
            if (idx == lastClipIndex)
            {
                idx = (idx + 1 + UnityEngine.Random.Range(0, clips.Count - 1)) % clips.Count;
            }
            lastClipIndex = idx;
            return idx;
        }

        private bool EnsureStationsCached()
        {
            if (cachedPathAnalizer == null)
            {
                cachedPathAnalizer = FindObjectOfType<PathAnalizer>();
                if (cachedPathAnalizer == null) return false;
            }

            if (majorStations.Count > 0) return true;

            PathAnalizer pa = cachedPathAnalizer;
            if (pa.stations == null || pa.points == null || pa.station_type == null) return false;

            bool includeRegular = Plugin.IncludeRegularPassengerStations.Value;

            for (int s = 0; s < pa.stations.Length; s++)
            {
                int[] pts = pa.stations[s];
                if (pts == null || pts.Length < 2) continue;

                int stationType = ResolveStationType(pa, pts);
                bool isMajorPassenger = stationType == 2 || (includeRegular && stationType == 1);
                if (!isMajorPassenger) continue;

                MajorStation station = new MajorStation { StationNumber = s + 1 };
                Vector3 sum = Vector3.zero;
                int count = 0;

                for (int k = 0; k + 1 < pts.Length; k += 2)
                {
                    int p1 = pts[k];
                    int p2 = pts[k + 1];
                    if (p1 < 0 || p1 >= pa.points.Length || p2 < 0 || p2 >= pa.points.Length) continue;

                    Vector3 a = pa.points[p1];
                    Vector3 b = pa.points[p2];
                    station.Segments.Add(new Segment { A = a, B = b });
                    sum += a + b;
                    count += 2;
                }

                if (station.Segments.Count == 0 || count == 0) continue;

                station.Center = sum / count;
                float maxR = 0f;
                foreach (Segment seg in station.Segments)
                {
                    maxR = Mathf.Max(maxR, Vector3.Distance(station.Center, seg.A));
                    maxR = Mathf.Max(maxR, Vector3.Distance(station.Center, seg.B));
                }
                station.ApproxRadius = maxR;
                majorStations.Add(station);
            }

            if (Plugin.Verbose.Value)
            {
                Plugin.Log.LogInfo($"Cached {majorStations.Count} major passenger station(s) on scene '{SceneManager.GetActiveScene().name}'.");
            }

            return majorStations.Count > 0;
        }

        private static int ResolveStationType(PathAnalizer pa, int[] pts)
        {
            if (pa.station_border != null)
            {
                for (int i = 0; i < pts.Length; i++)
                {
                    int pt = pts[i];
                    if (pt >= 0 && pt < pa.station_border.Length && Mathf.Abs(pa.station_border[pt]) == 1)
                    {
                        if (pt < pa.station_type.Length && pa.station_type[pt] != null && pa.station_type[pt].Length > 0)
                        {
                            return pa.station_type[pt][0];
                        }
                    }
                }
            }

            for (int i = 0; i < pts.Length; i++)
            {
                int pt = pts[i];
                if (pt >= 0 && pt < pa.station_type.Length && pa.station_type[pt] != null && pa.station_type[pt].Length > 0)
                {
                    int st = pa.station_type[pt][0];
                    if (st != 0) return st;
                }
            }

            return 0;
        }

        private bool TryGetListenerPosition(out Vector3 pos)
        {
            if (cachedListener == null || !cachedListener.isActiveAndEnabled)
            {
                cachedListener = FindObjectOfType<AudioListener>();
            }

            if (cachedListener != null && cachedListener.isActiveAndEnabled)
            {
                pos = cachedListener.transform.position;
                return true;
            }

            if (Camera.main != null)
            {
                pos = Camera.main.transform.position;
                return true;
            }

            pos = Vector3.zero;
            return false;
        }

        private void FindNearestStation(Vector3 pos, out int nearestStationNumber, out float nearestDistance)
        {
            nearestStationNumber = -1;
            nearestDistance = float.MaxValue;
            float maxCheckDist = Mathf.Max(10f, Plugin.MaxDistance.Value);

            for (int i = 0; i < majorStations.Count; i++)
            {
                MajorStation st = majorStations[i];
                // Quick bounding-sphere rejection
                if (Vector3.Distance(pos, st.Center) - st.ApproxRadius > maxCheckDist) continue;

                float stationMinDist = float.MaxValue;
                for (int j = 0; j < st.Segments.Count; j++)
                {
                    Segment seg = st.Segments[j];
                    float d = DistanceToSegment(pos, seg.A, seg.B);
                    if (d < stationMinDist) stationMinDist = d;
                }

                if (stationMinDist < nearestDistance)
                {
                    nearestDistance = stationMinDist;
                    nearestStationNumber = st.StationNumber;
                }
            }
        }

        private static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq <= 0.0001f) return Vector3.Distance(p, a);
            float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / lenSq);
            Vector3 proj = a + ab * t;
            return Vector3.Distance(p, proj);
        }
    }
}
