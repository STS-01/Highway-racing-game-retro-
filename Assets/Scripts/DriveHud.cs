using UnityEngine;

[DefaultExecutionOrder(-20)]
public sealed class DriveHud : MonoBehaviour
{
    public DriveController drive;
    public DrivingCamera view;
    public PrototypeWorld world;
    public Vector3 finish, finishForward;
    const float RaceSeconds=360f, CountdownSeconds=3f;
    enum RacePhase { Ready, Countdown, Running, Finished, Retired }
    RacePhase phase;
    float remaining=RaceSeconds, countdownEndsAt, raceStartAt, bannerUntil;
    Vector3 gridPosition, previousRacePosition;
    Quaternion gridRotation;
    bool radioOn, cueAvailable, firstWarning, reminderWarning;
    float nextCueUpdate, cueShownAt, cueUntil;
    int warnedTurn=-1;
    AudioSource radio;
    int routeHint=-1;
    PrototypeWorld.TurnCue cue;
    readonly Texture2D[] turnIcons=new Texture2D[6];
    GUIStyle label, heading, panel, hint;
    readonly Texture2D[] raceBanners=new Texture2D[6];
    Texture2D tireSqueal;
    float squealAt=-10, quietTime;
    int cornerSide;
    bool squealLeft;
    void Start()
    {
        gridPosition=transform.position; gridRotation=transform.rotation;
        radio=gameObject.AddComponent<AudioSource>();
        radio.playOnAwake=false; radio.loop=true; radio.volume=.45f;
        radio.clip=Resources.Load<AudioClip>("radio_track");
        // Build once, before the countdown, so the lettering does not hitch.
        for(int i=0;i<3;i++) raceBanners[i]=RaceBannerArt.Build((i+1).ToString());
        raceBanners[3]=RaceBannerArt.Build("START");
        raceBanners[4]=RaceBannerArt.Build("FINISH");
        raceBanners[5]=RaceBannerArt.Build("RETIRE");
        tireSqueal=RaceBannerArt.BuildTireSqueal();
    }
    void ToggleRadio()
    {
        if (!radio || !radio.clip) return;
        radioOn=!radioOn;
        if(radioOn) radio.Play(); else radio.Stop();
    }
    void BeginRace()
    {
        if(!drive) return;
        drive.PrepareRaceStart(gridPosition,gridRotation);
        phase=RacePhase.Countdown;
        remaining=RaceSeconds;
        countdownEndsAt=Time.time+CountdownSeconds;
        bannerUntil=0;
        squealAt=-10; quietTime=0; cornerSide=0;
        previousRacePosition=transform.position;
        routeHint=-1; warnedTurn=-1; cueUntil=0;
        firstWarning=reminderWarning=cueAvailable=false;
    }

    void Update()
    {
        if(Input.GetKeyDown(KeyCode.R)) ToggleRadio();
        if(phase==RacePhase.Countdown && Time.time>=countdownEndsAt)
        {
            phase=RacePhase.Running;
            raceStartAt=Time.time;
            bannerUntil=Time.time+1.15f;
            previousRacePosition=transform.position;
            drive.ReleaseRaceStart();
        }
        if(phase==RacePhase.Running)
            remaining=Mathf.Max(0,RaceSeconds-(Time.time-raceStartAt));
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
    }

    // Test the swept car center against the gate plane, not a proximity
    // sphere. A nearby car, a reverse crossing, or a car outside the road
    // width cannot accidentally trigger FINISH.
    bool CrossedFinish(Vector3 from, Vector3 to, out float fraction)
    {
        fraction=0;
        Vector3 forward=finishForward; forward.y=0;
        if(forward.sqrMagnitude<.001f) return false;
        forward.Normalize();
        float a=Vector3.Dot(from-finish,forward), b=Vector3.Dot(to-finish,forward);
        if(a>=0 || b<0 || b-a<.00001f) return false;
        fraction=-a/(b-a);
        Vector3 at=Vector3.Lerp(from,to,fraction)-finish;
        Vector3 side=Vector3.Cross(Vector3.up,forward);
        return Mathf.Abs(Vector3.Dot(at,side))<=PrototypeWorld.RoadHalfWidth+.5f && Mathf.Abs(at.y)<=2f;
    }

    void LateUpdate()
    {
        UpdateSqueal();
        if(phase!=RacePhase.Running) return;
        Vector3 now=transform.position;
        bool crossed=CrossedFinish(previousRacePosition,now,out float fraction);
        previousRacePosition=now;
        float crossingTime=Time.time-Time.deltaTime*(1-fraction);
        if(crossed && crossingTime<=raceStartAt+RaceSeconds)
        {
            remaining=Mathf.Clamp(RaceSeconds-(crossingTime-raceStartAt),0,RaceSeconds);
            phase=RacePhase.Finished; bannerUntil=Time.time+4f;
        }
        else if(remaining<=0)
        {
            remaining=0; phase=RacePhase.Retired; bannerUntil=Time.time+4f;
        }
    }

    void UpdateSqueal()
    {
        if (!drive || !view || !view.InkEnabled || drive.RaceCountdownLocked ||
            phase==RacePhase.Finished || phase==RacePhase.Retired || Time.time<bannerUntil)
        {
            squealAt=-10; cornerSide=0;
            return;
        }
        // A short accent for a slide or a committed grip turn. Measure the
        // bend of the path so tapping steering on a straight won't flash it.
        float lateral=Mathf.Abs(drive.TravelTurnRate)*drive.Speed;
        bool hardTurn=drive.Speed>7 && lateral>9 && Mathf.Abs(drive.Steering)>.48f;
        bool corner=drive.Grounded && !drive.ReverseGear && (drive.IsDrifting || hardTurn);
        if (!corner)
        {
            quietTime+=Time.deltaTime;
            if (quietTime>.24f) cornerSide=0;
            return;
        }
        quietTime=0;
        int side=drive.TravelTurnRate>=0 ? 1 : -1;
        if (side==cornerSide || Time.time-squealAt<.92f) return;
        // A drift transfer gets another accent. Passing through 180° alone
        // shouldn't cause a second burst from the signed angle wrapping.
        if (cornerSide!=0 && (Mathf.Abs(drive.DriftAngle)>85 || Mathf.Abs(drive.TravelTurnRate)<.45f)) return;
        cornerSide=side;
        squealLeft=side>0;
        squealAt=Time.time;
    }

    void DrawSqueal(float width,float height)
    {
        float t=Time.time-squealAt;
        if (!tireSqueal || t<0 || t>.76f || Time.time<bannerUntil) return;
        float punch=Mathf.SmoothStep(.68f,1.07f,Mathf.Clamp01(t/.105f));
        float settle=.07f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.105f,.22f,t));
        float h=height*.33f*(punch-settle);
        float w=h*tireSqueal.width/tireSqueal.height;
        // Place it outside the bend without mirroring the characters.
        float x=squealLeft ? width*.135f : width*.855f;
        float y=height*(squealLeft ? .51f : .36f)-t*26;
        Color old=GUI.color;
        GUI.color=new Color(1,1,1,Mathf.Clamp01(t/.045f)*(1-Mathf.InverseLerp(.48f,.76f,t)));
        GUI.DrawTexture(new Rect(x-w*.5f,y-h*.5f,w,h),tireSqueal);
        GUI.color=old;
    }

    void DrawRaceBanner(float width,float height)
    {
        int index=-1;
        if(phase==RacePhase.Countdown)
            index=Mathf.Clamp(Mathf.CeilToInt(countdownEndsAt-Time.time),1,3)-1;
        else if(Time.time<bannerUntil)
        {
            if(phase==RacePhase.Running) index=3;
            else if(phase==RacePhase.Finished) index=4;
            else if(phase==RacePhase.Retired) index=5;
        }
        if(index<0 || !raceBanners[index]) return;
        Texture2D art=raceBanners[index];
        float h=height*(index<3 ? .27f : .225f);
        float w=h*art.width/art.height;
        if(w>width*.88f) { w=width*.88f; h=w*art.height/art.width; }
        GUI.DrawTexture(new Rect((width-w)*.5f,(height-h)*.5f,w,h),art,ScaleMode.ScaleToFit,true);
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
        GUI.Box(new Rect(16,16,278,radio && radio.clip ? 164 : 132),"",panel);
        GUI.Label(new Rect(30,22,250,34),$"{Mathf.CeilToInt(remaining)/60:00}:{Mathf.CeilToInt(remaining)%60:00}   TOUGE",heading);
        GUI.Label(new Rect(30,58,250,27),$"{drive.Speed*3.6f:000} km/h    GEAR {(drive.ReverseGear ? "R" : drive.Gear.ToString())}",label);
        GUI.Label(new Rect(30,85,120,25),$"RPM {drive.EngineRpm:0}",label);
        if (drive.IsDrifting) GUI.Label(new Rect(152,85,135,25),$"DRIFT {drive.DriftAngle:0}°",label);
        if(phase==RacePhase.Ready && GUI.Button(new Rect(30,113,128,27),"START RUN")) BeginRace();
        if(phase==RacePhase.Finished || phase==RacePhase.Retired)
        {
            GUI.Label(new Rect(30,113,100,27),phase==RacePhase.Finished ? "FINISH" : "RETIRE",hint);
            if(Time.time>=bannerUntil && GUI.Button(new Rect(132,113,110,27),"RETRY")) BeginRace();
        }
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
        GUI.Box(new Rect(16,height-38,650,26),"",panel);
        GUI.Label(new Rect(25,height-36,640,23),"WASD Drive   Space Handbrake   C Camera   H Lights   F Filter   V Ink   RMB Orbit",hint);
        DrawSqueal(width,height);
        DrawRaceBanner(width,height);
        GUI.matrix=old;
    }
    void OnDestroy()
    {
        if(tireSqueal) Destroy(tireSqueal);
        foreach(var tex in turnIcons) if(tex) Destroy(tex);
        foreach(var tex in raceBanners) if(tex) Destroy(tex);
    }
}
