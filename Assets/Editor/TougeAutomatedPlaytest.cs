#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Tests the real mountain course in a temporary Play Mode session. No test
// track, new scene geometry, input remapping or changes to player builds.
[InitializeOnLoad]
public static class TougeAutomatedPlaytest
{
    const string Pending = "TOUGE.AutomatedPlaytest.Pending";
    const string Batch = "TOUGE.AutomatedPlaytest.Batch";
    const string ScenePath = "Assets/Scenes/Touge.unity";
    static Suite suite;
    static bool finishing;
    static double started;
    static int previousCaptureRate;

    static TougeAutomatedPlaytest()
    {
        EditorApplication.update += Tick;
        EditorApplication.playModeStateChanged += OnPlayMode;
    }

    [MenuItem("TOUGE/Run automated playtest (both modes)")]
    public static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorSceneManager.OpenScene(ScenePath);
        StartSession(false);
    }
    [MenuItem("TOUGE/Run automated playtest (both modes)", true)]
    static bool CanRun() => !EditorApplication.isPlayingOrWillChangePlaymode;

    // CLI: Unity -batchmode -projectPath <copy> -executeMethod
    // TougeAutomatedPlaytest.RunBatch -logFile <log> (do not pass -quit).
    public static void RunBatch()
    {
        EditorSceneManager.OpenScene(ScenePath);
        StartSession(true);
    }

    static void StartSession(bool batch)
    {
        SessionState.SetBool(Pending,true);
        SessionState.SetBool(Batch,batch);
        SessionState.SetBool("TOUGE.AutomatedPlaytest.Completed",false);
        finishing = false;
        EditorApplication.isPlaying = true;
    }

    static void Tick()
    {
        if (!SessionState.GetBool(Pending,false) || !EditorApplication.isPlaying || finishing) return;
        if (started == 0) started = EditorApplication.timeSinceStartup;
        if (EditorApplication.timeSinceStartup-started > 360)
        {
            Finish("Automated playtest timed out.",false);
            return;
        }
        if (suite == null)
        {
            var drive = UnityEngine.Object.FindAnyObjectByType<DriveController>();
            var world = UnityEngine.Object.FindAnyObjectByType<PrototypeWorld>();
            if (!drive || !world || world.DiagnosticRoute.Count < 20) return;
            previousCaptureRate = Time.captureFramerate;
            Time.captureFramerate = 60;
            suite = new Suite(drive,world.DiagnosticRoute);
            suite.Start();
        }
        else if (suite.Done) Finish(suite.Report(),true);
    }
    static void Finish(string report, bool completed)
    {
        finishing = true;
        if (suite != null) suite.Detach();
        Time.captureFramerate = previousCaptureRate;
        string directory = Path.Combine(Directory.GetCurrentDirectory(),"Logs");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory,"TOUGE-Playtest.txt");
        File.WriteAllText(path,report);
        Debug.Log(report + "\nSaved report: " + path);
        SessionState.SetBool("TOUGE.AutomatedPlaytest.Completed",completed);
        EditorApplication.isPlaying = false;
    }
    static void OnPlayMode(PlayModeStateChange change)
    {
        if (change != PlayModeStateChange.EnteredEditMode || !SessionState.GetBool(Pending,false)) return;
        bool batch = SessionState.GetBool(Batch,false);
        bool completed = SessionState.GetBool("TOUGE.AutomatedPlaytest.Completed",false);
        SessionState.SetBool(Pending,false);
        SessionState.SetBool(Batch,false);
        SessionState.SetBool("TOUGE.AutomatedPlaytest.Completed",false);
        suite = null; started = 0; finishing = false;
        if (batch) EditorApplication.Exit(completed ? 0 : 1);
    }

    sealed class Suite
    {
        readonly DriveController car;
        readonly IReadOnlyList<Vector3> road;
        readonly List<string> results = new List<string>();
        int mode, phase, nearest, hairpinStart, hairpinEnd;
        float elapsed, pathLength, peakSpeed, peakAngle, previousSpeed, contactTime, contactSpeed, minimumAfterContact;
        float sixty, hundred, releaseSpeed, releaseAngle, angleAfterRelease, maxRailOffset;
        Vector3 origin, lastPosition;
        bool touched, DoneFlag;
        public bool Done => DoneFlag;
        public Suite(DriveController car, IReadOnlyList<Vector3> road)
        {
            this.car = car; this.road = road;
            // Pick the first tight bend in the actual course. The target
            // spans a heading change of at least 100 degrees.
            for (int i=6;i<road.Count-25;i++)
            {
                if (Mathf.Abs(Quaternion.Angle(Heading(i),Heading(i+24))) < 100) continue;
                hairpinStart = Mathf.Max(1,i-5);
                hairpinEnd = i+24;
                break;
            }
        }
        static float Kmh(float speed) => speed*3.6f;
        static Vector3 Flat(Vector3 v) { v.y = 0; return v; }
        Quaternion Heading(int i)
        {
            Vector3 direction = Flat(road[Mathf.Min(i+1,road.Count-1)]-road[Mathf.Max(i-1,0)]);
            return Quaternion.LookRotation(direction.normalized,Vector3.up);
        }
        void ResetAt(int i, float lateral, float kmh, float yaw = 0)
        {
            var q = Heading(i);
            var pos = road[i] + q*Vector3.right*lateral + Vector3.up*.17f;
            car.DiagnosticReset(pos,q*Quaternion.Euler(0,yaw,0),mode == 1,kmh/3.6f);
            nearest = i;
            origin = lastPosition = car.transform.position;
            elapsed = pathLength = peakSpeed = peakAngle = maxRailOffset = 0;
            sixty = hundred = releaseSpeed = releaseAngle = angleAfterRelease = -1;
            contactTime = contactSpeed = minimumAfterContact = -1;
            previousSpeed = Kmh(car.Speed);
            touched = false;
        }
        public void Start()
        {
            car.DiagnosticControls = Inputs;
            car.DiagnosticAfterStep = Observe;
            BeginPhase();
        }
        public void Detach() { car.DiagnosticControls = null; car.DiagnosticAfterStep = null; }
        void BeginPhase()
        {
            switch (phase)
            {
                case 0:
                    results.Add(mode == 0 ? "\nRALLY AWD" : "\nTOUGE ARCADE");
                    ResetAt(5,0,0); break;
                case 1: ResetAt(1,0,0); break;
                case 2: ResetAt(1,0,125); break;
                case 3: ResetAt(1,0,100); break;
                case 4: ResetAt(1,-1.5f,55); break;
                case 5: ResetAt(2,2.45f,80,8); break;
                case 6:
                    if (hairpinEnd == 0)
                    {
                        results.Add("Hairpin: no suitable bend found / INCONCLUSIVE");
                        Next(); return;
                    }
                    ResetAt(hairpinStart,0,45); break;
            }
        }
        void Next()
        {
            phase++;
            if (phase == 7)
            {
                phase = 0;
                mode++;
                if (mode == 2) { DoneFlag = true; Detach(); return; }
            }
            BeginPhase();
        }
        float FollowRoad()
        {
            Vector3 p = car.transform.position;
            int bestIndex = nearest;
            float best = float.MaxValue;
            for (int i=Mathf.Max(0,nearest-4); i<Mathf.Min(road.Count,nearest+16); i++)
            {
                float dist = Flat(p-road[i]).sqrMagnitude;
                if (dist < best) { best = dist; bestIndex = i; }
            }
            nearest = bestIndex;
            float look = Mathf.Lerp(7,20,Mathf.Clamp01(car.Speed/33));
            int target = nearest;
            float distance = 0;
            while (target < road.Count-1 && distance < look)
            {
                distance += Vector3.Distance(road[target],road[target+1]); target++;
            }
            Vector3 desired = Flat(road[target]-p);
            if (desired.sqrMagnitude < .01f) return 0;
            float error = Vector3.SignedAngle(car.transform.forward,desired,Vector3.up);
            // Proportional scripted steering (not proof of keyboard-player skill).
            return Mathf.Clamp(error/14,-1,1);
        }
        DriveController.DiagnosticInput Inputs()
        {
            switch (phase)
            {
                case 0: return default;
                case 1: return new DriveController.DiagnosticInput(1,0,FollowRoad());
                case 2: return new DriveController.DiagnosticInput(1,0,FollowRoad());
                case 3: return new DriveController.DiagnosticInput(0,1,FollowRoad());
                case 4: return new DriveController.DiagnosticInput(1,0,1,elapsed<.40f);
                case 5: return default;
                case 6: return new DriveController.DiagnosticInput(car.Speed*3.6f<43 ? 1 : 0,car.Speed*3.6f>48 ? 1 : 0,FollowRoad());
                default: return default;
            }
        }
        float RoadOffset()
        {
            Vector3 p = car.transform.position;
            float best = float.MaxValue;
            for (int i=Mathf.Max(0,nearest-3);i<Mathf.Min(road.Count-1,nearest+25);i++)
            {
                Vector3 a = road[i], d = Flat(road[i+1]-a), q = Flat(p-a);
                float t = Mathf.Clamp01(Vector3.Dot(q,d)/Mathf.Max(d.sqrMagnitude,.001f));
                best = Mathf.Min(best,(q-d*t).sqrMagnitude);
            }
            return Mathf.Sqrt(best);
        }
        void Observe(float dt, bool rail)
        {
            elapsed += dt;
            float speed = Kmh(car.Speed);
            pathLength += Flat(car.transform.position-lastPosition).magnitude;
            lastPosition = car.transform.position;
            peakSpeed = Mathf.Max(peakSpeed,speed);
            peakAngle = Mathf.Max(peakAngle,Mathf.Abs(car.DriftAngle));
            if (rail && !touched)
            {
                touched = true; contactTime = elapsed; contactSpeed = previousSpeed;
                minimumAfterContact = speed;
            }
            if (touched && elapsed-contactTime <= .35f)
                minimumAfterContact = Mathf.Min(minimumAfterContact,speed);
            previousSpeed = speed;
            switch (phase)
            {
                case 0:
                    if (elapsed >= 3)
                    {
                        float creep = Flat(car.transform.position-origin).magnitude;
                        results.Add($"Stationary on grade: {(creep<.15f && peakSpeed<1 ? "PASS" : "CHECK")} | movement {creep:0.000} m; peak {peakSpeed:0.0} km/h");
                        Next();
                    }
                    break;
                case 1:
                    if (sixty<0 && speed>=60) sixty=elapsed;
                    if (hundred<0 && speed>=100) hundred=elapsed;
                    if (elapsed>=20 || hundred>=0 || touched)
                    {
                        results.Add($"Acceleration (course following): {(touched ? "RAIL CONTACT / INCONCLUSIVE" : hundred<0 ? "100 NOT REACHED" : "MEASURED")} | 0-60 {(sixty<0 ? "N/A" : sixty.ToString("0.00")+" s")}; 0-100 {(hundred<0 ? "N/A" : hundred.ToString("0.00")+" s")}; peak {peakSpeed:0.0} km/h");
                        Next();
                    }
                    break;
                case 2:
                    if (elapsed>=.35f)
                    {
                        results.Add($"Speed cap (seeded 125 km/h): {(peakSpeed<=120.1f ? "PASS" : "CHECK")} | maximum after first physics step {peakSpeed:0.00} km/h");
                        Next();
                    }
                    break;
                case 3:
                    if (speed<2 || elapsed>=12 || touched)
                    {
                        results.Add($"Braking (seeded 100 km/h): {(touched ? "RAIL CONTACT / INCONCLUSIVE" : speed<2 ? "MEASURED" : "CHECK")} | {elapsed:0.00} s; {pathLength:0.0} m; final {speed:0.0} km/h");
                        Next();
                    }
                    break;
                case 4:
                    if (releaseSpeed<0 && elapsed>=.40f) { releaseSpeed=speed; releaseAngle=Mathf.Abs(car.DriftAngle); }
                    if (elapsed>=.40f) angleAfterRelease=Mathf.Max(angleAfterRelease,Mathf.Abs(car.DriftAngle));
                    if (elapsed>=.85f || touched)
                    {
                        results.Add($"Handbrake turn (seeded 55 km/h): {(touched ? "RAIL CONTACT / INCONCLUSIVE" : "MEASURED")} | peak drift {peakAngle:0.0} deg; at release {releaseAngle:0.0} deg / {releaseSpeed:0.0} km/h; post-release angle {angleAfterRelease:0.0} deg; final {speed:0.0} km/h");
                        Next();
                    }
                    break;
                case 5:
                    maxRailOffset = Mathf.Max(maxRailOffset,RoadOffset());
                    if ((touched && elapsed-contactTime>=.35f) || elapsed>=2)
                    {
                        string status = !touched ? "NO CONTACT / INCONCLUSIVE" : minimumAfterContact>20 && maxRailOffset<4.55f ? "PASS" : "CHECK";
                        results.Add($"Guardrail graze (seeded 80 km/h): {status} | {(touched ? $"entry {contactSpeed:0.0} km/h; minimum next 0.35 s {minimumAfterContact:0.0} km/h; max center offset {maxRailOffset:0.00} m" : "rail not reached")}");
                        Next();
                    }
                    break;
                case 6:
                    if (touched || nearest>=hairpinEnd || elapsed>=14)
                    {
                        string status = touched ? "RAIL CONTACT" : nearest>=hairpinEnd ? "COMPLETED" : "TIMEOUT";
                        results.Add($"Hairpin (scripted 45 km/h target): {status} | {elapsed:0.00} s; peak {peakSpeed:0.0} km/h / {peakAngle:0.0} deg drift; sample {nearest}/{hairpinEnd}");
                        Next();
                    }
                    break;
            }
        }
        public string Report() => "TOUGE AUTOMATED PLAYTEST\nExisting course / both handling models\nSeeded tests isolate specific behaviour; scripted route-following is not human driving. PASS gates are basic regressions, not handling-quality ratings.\n" + string.Join("\n",results);
    }
}
#endif
