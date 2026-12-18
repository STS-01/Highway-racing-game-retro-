using UnityEngine;

public sealed class DriveHud : MonoBehaviour
{
    public DriveController drive;
    public PrototypeWorld world;
    public Vector3 finish;
    float remaining = 900, nextCueUpdate, cueShownAt, cueUntil;
    bool running, radioOn, cueAvailable, firstWarning, reminderWarning;
    int warnedTurn=-1;
    string result;
    AudioSource radio;
    int routeHint=-1;
    PrototypeWorld.TurnCue cue;
    readonly Texture2D[] turnIcons=new Texture2D[6];
    GUIStyle label, heading, panel, hint;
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
            cueAvailable=world && drive && !drive.ReverseGear &&
                world.UpcomingTurn(transform.position,transform.forward,ref routeHint,out cue);
            if(!cueAvailable) cueUntil=0;
            else
            {
                if(cue.id!=warnedTurn)
                {
                    warnedTurn=cue.id;
                    firstWarning=reminderWarning=false;
                    cueUntil=0;
                }
                // About 2.5 seconds of approach at speed, but no persistent
                // icon on long straights or while parked near a corner.
                float trigger=Mathf.Clamp(drive.Speed*2.6f,32,90);
                if(drive.Speed>1.5f && !firstWarning && cue.distance<=trigger)
                {
                    firstWarning=true;
                    reminderWarning=cue.distance<=16;
                    cueShownAt=Time.time; cueUntil=Time.time+2.2f;
                }
                else if(drive.Speed>1.5f && firstWarning && !reminderWarning &&
                    cue.distance>0 && cue.distance<=16 && Time.time>cueUntil+1.25f)
                {
                    reminderWarning=true;
                    cueShownAt=Time.time; cueUntil=Time.time+1.35f;
                }
            }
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

        if(cueAvailable && Time.time<cueUntil)
        {
            float angle=Mathf.Abs(cue.angle);
            int severity=angle>=120 ? 2 : angle>=60 ? 1 : 0;
            Color accent=severity==2 ? new Color(1,.38f,.21f) : severity==1 ? new Color(1,.76f,.25f) : new Color(.45f,.91f,.78f);
            const float size=78;
            Rect card=new Rect((width-size)*.5f,18,size,size);
            float alpha=Mathf.Min(Mathf.Clamp01((Time.time-cueShownAt)/.12f),Mathf.Clamp01((cueUntil-Time.time)/.28f));
            Color previous=GUI.color;
            GUI.color=new Color(.04f,.055f,.075f,.91f*alpha);
            GUI.DrawTexture(card,Texture2D.whiteTexture);
            // A square sign, not a permanent navigation panel.
            GUI.color=new Color(accent.r,accent.g,accent.b,.80f*alpha);
            GUI.DrawTexture(new Rect(card.x,card.y,card.width,3),Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(card.x,card.yMax-3,card.width,3),Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(card.x,card.y,3,card.height),Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(card.xMax-3,card.y,3,card.height),Texture2D.whiteTexture);
            GUI.color=new Color(accent.r,accent.g,accent.b,alpha);
            GUI.DrawTexture(new Rect(card.x+7,card.y+7,64,64),TurnIcon(severity,cue.angle>0),ScaleMode.ScaleToFit,true);
            GUI.color=previous;
        }
        GUI.Box(new Rect(16,height-38,657,26),"",panel);
        GUI.Label(new Rect(25,height-36,647,23),"WASD Drive   Space Handbrake   C Camera   H Lights   L Line   V Filter   RMB Orbit",hint);
        GUI.matrix=old;
    }
    void OnDestroy()
    {
        foreach(var tex in turnIcons) if(tex) Destroy(tex);
    }
}
