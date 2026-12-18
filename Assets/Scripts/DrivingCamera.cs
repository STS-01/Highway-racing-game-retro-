using UnityEngine;

public sealed class DrivingCamera : MonoBehaviour
{
    public Transform target;
    public DriveController drive;
    public CarPresentation visual;
    int mode;
    Camera view;
    bool initialized;
    float orbitYaw, orbitPitch;
    Vector3 lastMouse;
    void Awake() { view = GetComponent<Camera>(); }
    void Update()
    {
        if (Input.GetKeyDown(KeyCode.C))
        {
            mode = (mode + 1) % 4;
            orbitYaw = orbitPitch = 0;
            if (visual) visual.SetCockpit(mode == 3);
        }
        if (mode == 0 && Input.GetMouseButton(1))
        {
            if (!Input.GetMouseButtonDown(1))
            {
                Vector3 delta = Input.mousePosition - lastMouse;
                orbitYaw += delta.x * .25f;
                orbitPitch = Mathf.Clamp(orbitPitch - delta.y * .25f,-25,48);
            }
        }
        lastMouse = Input.mousePosition;
        if (Input.GetKeyDown(KeyCode.Escape)) orbitYaw = orbitPitch = 0;
    }
    void LateUpdate()
    {
        if (!target) return;
        Vector3[] offsets = { new Vector3(0,2.2f,-6), new Vector3(0,1.1f,1.5f),
            new Vector3(0,.65f,2.1f), new Vector3(-.34f,1.17f,-.15f) };
        Vector3 pos = target.TransformPoint(mode == 0
            ? Quaternion.Euler(orbitPitch,orbitYaw,0) * offsets[mode] : offsets[mode]);
        Quaternion rot = Quaternion.LookRotation(target.forward + (mode == 0 ? Vector3.down * .15f : Vector3.zero), Vector3.up);
        if (mode == 0 && (Mathf.Abs(orbitYaw) > .01f || Mathf.Abs(orbitPitch) > .01f))
            rot = Quaternion.LookRotation(target.TransformPoint(new Vector3(0,1,0)) - pos,Vector3.up);
        if (!initialized) { transform.position = pos; transform.rotation = rot; initialized = true; }
        if (mode == 0) transform.position = Vector3.Lerp(transform.position, pos, 1 - Mathf.Exp(-9 * Time.deltaTime));
        else transform.position = pos;
        transform.rotation = Quaternion.Slerp(transform.rotation, rot, 1 - Mathf.Exp(-12 * Time.deltaTime));
        if (view && drive) view.fieldOfView = Mathf.Lerp(75, 82, Mathf.Clamp01(drive.Speed / drive.maxSpeed));
    }
}
