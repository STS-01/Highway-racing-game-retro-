using System.Collections.Generic;
using UnityEngine;

public sealed class CourseDetails : MonoBehaviour
{
    GameObject guide;
    Material post, sign, bright, line;
    public bool GuideVisible => guide && guide.activeSelf;
    void Block(string name, Vector3 pos, Quaternion rot, Vector3 size, Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube); go.name = name;
        go.transform.SetParent(transform, false); go.transform.position = pos;
        go.transform.rotation = rot; go.transform.localScale = size;
        go.GetComponent<Renderer>().sharedMaterial = mat; Destroy(go.GetComponent<Collider>());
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
        line = PrototypeWorld.Surface(new Color(.10f,.78f,.67f),.35f);
        for (int i = 0; i < route.Count - 1; i += 6)
        {
            Vector3 side = Side(route,i), p = route[i];
            Vector3 forward = Vector3.Cross(side,Vector3.up);
            var rot = Quaternion.LookRotation(forward,Vector3.up);
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 at = p + side * (s * 4.55f);
                Block("Rail post",at + Vector3.up*.42f,rot,new Vector3(.14f,.94f,.14f),post);
                if (i % 18 == 0)
                    Block("Reflector",at + Vector3.up*1.04f,rot,new Vector3(.12f,.15f,.12f),bright);
            }
            if (i > 0 && i % 60 == 0)
            {
                Vector3 at = p + side * 6.0f;
                Block("Sign post",at + Vector3.up*1.1f,rot,new Vector3(.12f,2.2f,.12f),post);
                Block("Route sign",at + Vector3.up*2.2f,rot,new Vector3(1.8f,.8f,.12f),sign);
                Block("Reflective stripe",at + Vector3.up*2.2f - forward*.07f,rot,new Vector3(1.3f,.10f,.03f),bright);
            }
        }
        Gate(route,0,"START"); Gate(route,route.Count-1,"FINISH");
        var verts = new List<Vector3>(); var tris = new List<int>();
        for (int i = 0; i < route.Count; i++)
        {
            Vector3 side = Side(route,i);
            int before = Mathf.Max(0,i-5), after = Mathf.Min(route.Count-1,i+5);
            Vector3 incoming = (route[i]-route[before]).normalized;
            Vector3 outgoing = (route[after]-route[i]).normalized;
            float bend = Vector3.Cross(incoming,outgoing).y;
            Vector3 p = route[i] + side * (1.75f + Mathf.Clamp(bend*5,-1,1)) + Vector3.up*.145f;
            verts.Add(p-side*.065f); verts.Add(p+side*.065f);
            if (i > 0) { int a = (i-1)*2; tris.AddRange(new[] {a,a+2,a+1,a+1,a+2,a+3}); }
        }
        var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(verts); mesh.SetTriangles(tris,0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
        guide = new GameObject("Racing line"); guide.transform.SetParent(transform,false);
        guide.AddComponent<MeshFilter>().sharedMesh = mesh; guide.AddComponent<MeshRenderer>().sharedMaterial = line;
        guide.SetActive(false);
    }
    void Gate(List<Vector3> route, int i, string label)
    {
        Vector3 p = route[i], side = Side(route,i);
        Quaternion rot = Quaternion.LookRotation(Vector3.Cross(side,Vector3.up),Vector3.up);
        for (int s = -1; s <= 1; s += 2)
            Block(label+" pillar",p+side*(s*4.5f)+Vector3.up*2.6f,rot,new Vector3(.32f,5.2f,.32f),post);
        Block(label+" gantry",p+Vector3.up*5.2f,rot,new Vector3(9.4f,.8f,.32f),sign);
        var text = new GameObject(label); text.transform.SetParent(transform,false);
        text.transform.position = p + Vector3.up*5.2f - rot*Vector3.forward*.18f;
        text.transform.rotation = rot;
        var tm = text.AddComponent<TextMesh>(); tm.text = label; tm.anchor = TextAnchor.MiddleCenter;
        tm.alignment = TextAlignment.Center; tm.characterSize = .28f; tm.fontSize = 48; tm.color = Color.white;
    }
    void Update()
    {
        if (guide && Input.GetKeyDown(KeyCode.L)) guide.SetActive(!guide.activeSelf);
    }
}
