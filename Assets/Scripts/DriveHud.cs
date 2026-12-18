using UnityEngine;

public sealed class DriveHud : MonoBehaviour
{
    public DriveController drive;
    public PrototypeWorld world;
    public Vector3 finish;
    float remaining = 900, nextCueUpdate;
    bool running, radioOn, cueVisible;
    string result;
    AudioSource radio;
    int routeHint=-1;
    PrototypeWorld.TurnCue cue;
    readonly Texture2D[] turnIcons=new Texture2D[6];
    GUIStyle label, heading, panel, hint, turnTitle, turnDistance;
    void Start()
    {
        radio=gameObject.AddComponent<AudioSource>();
        radio.playOnAwake=false; radio.loop=true; radio.volume=.45f;
        radio.clip=Resources.Load<AudioClip>("radio_track");
    }
    void ToggleRadio()
    {
        if (!radio || !radio.clip) return;
        radioOn=!radioOn;
        if(radioOn) radio.Play(); else radio.Stop();
    }
    void Update()
    {
        if(Input.GetKeyDown(KeyCode.R)) ToggleRadio();
        if(Time.time>=nextCueUpdate)
        {
            nextCueUpdate=Time.time+.10f;
            cueVisible=world && drive && !drive.ReverseGear &&
                world.UpcomingTurn(transform.position,transform.forward,ref routeHint,out cue);
        }
        if(!running) return;
        remaining=Mathf.Max(0,remaining-Time.deltaTime);
        if(Vector3.Distance(transform.position,finish)<7) { result="FINISH / RUN COMPLETE"; running=false; }
        else if(remaining<=0) { result="TIME LIMIT"; running=false; }
    }

    static float SegmentDistance(Vector2 p,Vector2 a,Vector2 b)
    {
        Vector2 d=b-a;
        float t=Mathf.Clamp01(Vector2.Dot(p-a,d)/Mathf.Max(.001f,d.sqrMagnitude));
        return (p-a-d*t).magnitude;
    }
    // Original directional pictogram, with bend shape representing severity.
    Texture2D TurnIcon(int severity,bool right)
    {
        int index=severity*2+(right ? 1 : 0);
        if(turnIcons[index]) return turnIcons[index];
        Vector2[] path=severity==2
            ? new[]{new Vector2(17,56),new Vector2(17,28),new Vector2(22,19),new Vector2(32,15),new Vector2(42,19),new Vector2(47,28),new Vector2(47,50)}
            : severity==1
            ? new[]{new Vector2(17,56),new Vector2(17,32),new Vector2(21,23),new Vector2(30,19),new Vector2(53,19)}
            : new[]{new Vector2(22,56),new Vector2(25,39),new Vector2(32,29),new Vector2(46,20),new Vector2(53,15)};
        Vector2 tip=path[path.Length-1], direction=(tip-path[path.Length-2]).normalized;
        Vector2 basePoint=tip-direction*12, side=new Vector2(-direction.y,direction.x)*9;
        var tex=new Texture2D(64,64,TextureFormat.RGBA32,false);
        var pixels=new Color[64*64];
        for(int y=0;y<64;y++)
        for(int x=0;x<64;x++)
        {
            Vector2 p=new Vector2(right ? x : 63-x,63-y);
            float d=float.MaxValue;
            for(int i=0;i<path.Length-1;i++) d=Mathf.Min(d,SegmentDistance(p,path[i],path[i+1]));
            d=Mathf.Min(d,SegmentDistance(p,tip,basePoint+side));
            d=Mathf.Min(d,SegmentDistance(p,tip,basePoint-side));
            pixels[y*64+x]=new Color(1,1,1,1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(2.4f,3.7f,d)));
        }
        tex.SetPixels(pixels);tex.Apply();
        tex.wrapMode=TextureWrapMode.Clamp;tex.filterMode=FilterMode.Bilinear;
        turnIcons[index]=tex; return tex;
    }
    void OnGUI()
    {
        if(!drive) return;
        if(label==null)
        {
            label=new GUIStyle(GUI.skin.label){fontSize=17};
            label.normal.textColor=new Color(.87f,.91f,.94f);
            heading=new GUIStyle(label){fontSize=25,fontStyle=FontStyle.Bold};
            heading.normal.textColor=new Color(1,.83f,.50f);
            panel=new GUIStyle(GUI.skin.box);
            hint=new GUIStyle(label){fontSize=14};
            turnTitle=new GUIStyle(label){fontSize=21,fontStyle=FontStyle.Bold};
            turnDistance=new GUIStyle(label){fontSize=26,fontStyle=FontStyle.Bold};
        }
        Matrix4x4 old=GUI.matrix;
        float scale=Mathf.Max(.01f,Mathf.Min(Screen.width/1280f,Screen.height/720f));
        GUI.matrix=Matrix4x4.Scale(new Vector3(scale,scale,1));
        float width=Screen.width/scale, height=Screen.height/scale;
        GUI.Box(new Rect(16,16,278,radio && radio.clip ? 175 : 139),"",panel);
        GUI.Label(new Rect(30,22,250,34),$"{Mathf.CeilToInt(remaining)/60:00}:{Mathf.CeilToInt(remaining)%60:00}   TOUGE",heading);
        GUI.Label(new Rect(30,58,250,27),$"{drive.Speed*3.6f:000} km/h    GEAR {(drive.ReverseGear ? "R" : drive.Gear.ToString())}",label);
        GUI.Label(new Rect(30,85,250,25),$"{(drive.IsDrifting ? "DRIFT " : "RPM ")}{(drive.IsDrifting ? drive.DriftAngle.ToString("0")+"°" : drive.EngineRpm.ToString("0"))}",label);
        if(!running && result==null && GUI.Button(new Rect(30,113,128,27),"START RUN")) running=true;
        if(result!=null) GUI.Label(new Rect(30,113,250,27),result,hint);
        if(radio && radio.clip && GUI.Button(new Rect(30,145,142,27),radioOn ? "RADIO ON (R)" : "RADIO OFF (R)")) ToggleRadio();

        if(cueVisible)
        {
            float angle=Mathf.Abs(cue.angle);
            int severity=angle>=120 ? 2 : angle>=60 ? 1 : 0;
            bool right=cue.angle>0;
            Color accent=severity==2 ? new Color(1,.38f,.21f) : severity==1 ? new Color(1,.76f,.25f) : new Color(.45f,.91f,.78f);
            Rect card=new Rect(width-275,18,255,104);
            Color oldColor=GUI.color;
            GUI.color=new Color(.065f,.085f,.11f,.94f);
            GUI.DrawTexture(card,Texture2D.whiteTexture);
            GUI.color=accent;
            GUI.DrawTexture(new Rect(card.x,card.y,5,card.height),Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(card.x+15,card.y+16,72,72),TurnIcon(severity,right),ScaleMode.ScaleToFit,true);
            GUI.color=oldColor;
            string direction=right ? "RIGHT" : "LEFT";
            string kind=severity==2 ? "HAIRPIN " : severity==1 ? "SHARP " : "BEND ";
            GUI.Label(new Rect(card.x+97,card.y+15,154,28),kind+direction,turnTitle);
            GUI.Label(new Rect(card.x+97,card.y+47,150,36),cue.distance<=8 ? "NOW" : $"{Mathf.CeilToInt(cue.distance/5)*5} m",turnDistance);
        }
        GUI.Box(new Rect(16,height-38,595,26),"",panel);
        GUI.Label(new Rect(25,height-36,585,23),"WASD Drive   Space Handbrake   C Camera   H Lights   L Line   RMB Orbit",hint);
        GUI.matrix=old;
    }
    void OnDestroy()
    {
        foreach(var tex in turnIcons) if(tex) Destroy(tex);
    }
}
