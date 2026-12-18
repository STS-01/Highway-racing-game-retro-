using UnityEngine;

public sealed class DriveHud : MonoBehaviour
{
    public DriveController drive;
    public Vector3 finish;
    float remaining = 900;
    bool running, radioOn;
    string result;
    AudioSource radio;
    CarPresentation visual;
    CourseDetails course;
    GUIStyle label, heading, panel, modeTitle, modeHint;
    void Start()
    {
        visual = GetComponent<CarPresentation>();
        course = FindFirstObjectByType<CourseDetails>();
        radio = gameObject.AddComponent<AudioSource>();
        radio.playOnAwake = false; radio.loop = true; radio.volume = .45f;
        radio.clip = Resources.Load<AudioClip>("radio_track");
    }
    void ToggleRadio()
    {
        if (!radio || !radio.clip) return;
        radioOn = !radioOn;
        if (radioOn) radio.Play(); else radio.Stop();
    }
    void Update()
    {
        if (Input.GetKeyDown(KeyCode.R)) ToggleRadio();
        if (!running) return;
        remaining = Mathf.Max(0, remaining - Time.deltaTime);
        if (Vector3.Distance(transform.position, finish) < 7) { result = "FINISH // RUN COMPLETE"; running = false; }
        else if (remaining <= 0) { result = "TIME LIMIT"; running = false; }
    }
    void OnGUI()
    {
        if (!drive) return;
        if (label == null)
        {
            label = new GUIStyle(GUI.skin.label) { fontSize = 17 };
            label.normal.textColor = new Color(.84f,.88f,.92f);
            heading = new GUIStyle(label) { fontSize = 25, fontStyle = FontStyle.Bold };
            heading.normal.textColor = new Color(1,.83f,.50f);
            panel = new GUIStyle(GUI.skin.box);
            modeTitle = new GUIStyle(label) { fontSize = 22, fontStyle = FontStyle.Bold };
            modeTitle.normal.textColor = Color.white;
            modeHint = new GUIStyle(label) { fontSize = 14 };
        }
        Matrix4x4 old = GUI.matrix;
        float scale = Mathf.Min(Screen.width / 1280f,Screen.height / 720f);
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale,scale,1));
        float width = Screen.width / scale;
        GUI.Box(new Rect(16,16,365,236),"",panel);
        GUI.Label(new Rect(30,24,335,34),$"{Mathf.CeilToInt(remaining)/60:00}:{Mathf.CeilToInt(remaining)%60:00}   /   TEST RUN",heading);
        GUI.Label(new Rect(30,60,335,28),$"SPEED  {drive.Speed*3.6f:000} km/h    GEAR  {(drive.ReverseGear ? "R" : drive.Gear.ToString())}",label);
        GUI.Label(new Rect(30,88,335,28),$"DRIFT  {drive.DriftAngle:0.0} deg  {(drive.IsDrifting ? "ACTIVE" : "-")}   RPM {drive.EngineRpm:0}",label);
        if (!running && result == null && GUI.Button(new Rect(30,120,172,34),"START TEST RUN")) running = true;
        if (result != null) GUI.Label(new Rect(30,120,335,32),result,heading);
        if (GUI.Button(new Rect(30,160,172,32),radioOn ? "RADIO: ON (R)" : "RADIO: OFF (R)")) ToggleRadio();
        GUI.Label(new Rect(210,162,160,28),radio && radio.clip ? "" : "No track",label);
        GUI.Label(new Rect(30,198,340,24),$"LIGHTS: {(visual && visual.LightsOn ? "ON" : "OFF")} (H)   ROAD: DRY",label);
        GUI.Label(new Rect(30,222,340,24),$"LINE: {(course && course.GuideVisible ? "ON" : "OFF")} (L)",label);
        Rect badge = new Rect(width - 276, 58, 260, 166);
        GUI.DrawTexture(badge, Texture2D.whiteTexture, ScaleMode.StretchToFill, false);
        Color previousColor = GUI.color;
        GUI.color = new Color(.10f,.13f,.18f);
        GUI.DrawTexture(new Rect(badge.x + 2, badge.y + 2, badge.width - 4, badge.height - 4),
            Texture2D.whiteTexture);
        GUI.color = previousColor;
        GUI.color = drive.ArcadeMode ? new Color(.35f,.91f,.78f) : new Color(1f,.72f,.30f);
        GUI.DrawTexture(new Rect(badge.x + 2, badge.y + 2, 5, badge.height - 4), Texture2D.whiteTexture);
        GUI.color = previousColor;
        GUI.Label(new Rect(badge.x + 16,65,238,30),drive.ArcadeMode ? "TOUGE ARCADE" : "RALLY AWD",modeTitle);
        if (drive.ArcadeMode)
        {
            string state = drive.Handbrake > .15f ? "HANDBRAKE" : drive.IsDrifting ? "DRIFT ACTIVE"
                : drive.ArcadeEntryReady ? "TURN-IN READY" : "GRIP";
            GUI.Label(new Rect(badge.x+16,99,238,24),state,modeHint);
            GUI.Label(new Rect(badge.x+16,123,238,25),$"Drift angle   {drive.DriftAngle:0.0}°",modeHint);
            GUI.Label(new Rect(badge.x+16,146,238,22),"Brake / lift • turn • throttle",modeHint);
        }
        else
        {
            string state = drive.Handbrake > .15f ? "REAR LOCK ACTIVE" : drive.PowerSlip > .45f ? "POWER SLIP ACTIVE"
                : drive.IsDrifting ? "AWD DRIFT ACTIVE" : "GRIP";
            GUI.Label(new Rect(badge.x+16,99,238,24),state,modeHint);
            GUI.Label(new Rect(badge.x+16,123,238,23),drive.Handbrake > .15f ? "Rear lock / Front drive" :
                $"Front {drive.ActiveFrontTorqueShare*100:0}% / Rear {(1-drive.ActiveFrontTorqueShare)*100:0}%",modeHint);
            string handling = drive.Oversteer > .35f && drive.Oversteer >= drive.Understeer ? "OVERSTEER"
                : drive.Understeer > .35f ? "UNDERSTEER" : "BALANCED";
            GUI.color = handling == "OVERSTEER" ? new Color(.30f,.85f,1f)
                : handling == "UNDERSTEER" ? new Color(1f,.68f,.30f) : Color.white;
            GUI.Label(new Rect(badge.x + 16,146,238,25),handling,modeHint);
            GUI.color = previousColor;
            GUI.Label(new Rect(badge.x + 16,169,238,22),
                $"Tire slip   F {drive.FrontSlipDegrees:0}°   R {drive.RearSlipDegrees:0}°",modeHint);
        }
        GUI.Label(new Rect(badge.x+16,193,238,25),drive.ModeSwitchBlocked ? "Stop car to switch mode" : "P  Switch mode (stopped)",modeHint);
        GUI.Label(new Rect(width-245,16,220,36),"TOUGE // TEST RUN",heading);
        GUI.Label(new Rect(18,286,480,26),"WASD / Arrows   Space Handbrake   C Camera   RMB Orbit",label);
        GUI.matrix = old;
    }
}
