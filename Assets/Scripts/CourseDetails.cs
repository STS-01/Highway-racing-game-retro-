using System.Collections.Generic;
using UnityEngine;

public sealed class CourseDetails : MonoBehaviour
{
    Material post, sign, bright;
    void Block(string name, Vector3 pos, Quaternion rot, Vector3 size, Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube); go.name = name;
        go.transform.SetParent(transform, false); go.transform.position = pos;
        go.transform.rotation = rot; go.transform.localScale = size;
        go.GetComponent<Renderer>().sharedMaterial = mat;
        // Decorations must never obstruct the car, even during their creation frame.
        var collider=go.GetComponent<Collider>(); collider.enabled=false; Destroy(collider);
    }
    Vector3 Side(List<Vector3> route, int i)
    {
        var dir = route[Mathf.Min(i+1,route.Count-1)] - route[Mathf.Max(0,i-1)];
        return Vector3.Cross(Vector3.up,dir).normalized;
    }
    public void Build(List<Vector3> route)
    {
        post = PrototypeWorld.Surface(new Color(.32f,.35f,.36f),.45f);
        sign = PrototypeWorld.Surface(new Color(.12f,.21f,.25f),.3f);
        bright = PrototypeWorld.Surface(new Color(.95f,.72f,.20f),.3f);
        var world=GetComponent<PrototypeWorld>();
        for (int i = 0; i < route.Count - 1; i += 6)
        {
            Vector3 side = Side(route,i), p = route[i];
            Vector3 forward = Vector3.Cross(side,Vector3.up);
            var rot = Quaternion.LookRotation(forward,Vector3.up);
            float railOffset = world ? world.RailOffset(i) : PrototypeWorld.RailCenter;
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 at = p + side * (s * railOffset);
                Block("Rail post",at + Vector3.up*.42f,rot,new Vector3(.14f,.94f,.14f),post);
                if (i % 18 == 0)
                    Block("Reflector",at + Vector3.up*1.04f,rot,new Vector3(.12f,.15f,.12f),bright);
            }
            if (i > 0 && i % 60 == 0)
            {
                Vector3 at = p + side * (railOffset + 1.45f);
                Block("Sign post",at + Vector3.up*1.1f,rot,new Vector3(.12f,2.2f,.12f),post);
                Block("Route sign",at + Vector3.up*2.2f,rot,new Vector3(1.8f,.8f,.12f),sign);
                Block("Reflective stripe",at + Vector3.up*2.2f - forward*.07f,rot,new Vector3(1.3f,.10f,.03f),bright);
            }
        }
        Gate(route,0,"START"); Gate(route,route.Count-1,"FINISH");
    }
    void Gate(List<Vector3> route, int i, string label)
    {
        Vector3 p = route[i], side = Side(route,i);
        Quaternion rot = Quaternion.LookRotation(Vector3.Cross(side,Vector3.up),Vector3.up);
        for (int s = -1; s <= 1; s += 2)
            Block(label+" pillar",p+side*(s*8.4f)+Vector3.up*2.6f,rot,new Vector3(.32f,5.2f,.32f),post);
        Block(label+" gantry",p+Vector3.up*5.2f,rot,new Vector3(17.2f,.8f,.32f),sign);
        var text = new GameObject(label); text.transform.SetParent(transform,false);
        text.transform.position = p + Vector3.up*5.2f - rot*Vector3.forward*.18f;
        text.transform.rotation = rot;
        var tm = text.AddComponent<TextMesh>(); tm.text = label; tm.anchor = TextAnchor.MiddleCenter;
        tm.alignment = TextAlignment.Center; tm.characterSize = .28f; tm.fontSize = 48; tm.color = Color.white;
        text.AddComponent<WorldSignText>();
    }
}
