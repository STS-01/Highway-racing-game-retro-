using UnityEngine;

[RequireComponent(typeof(Camera))]
public sealed class DrivingCamera : MonoBehaviour
{
    public Transform target;
    public DriveController drive;
    public CarPresentation visual;
    [SerializeField] float chaseDistance = 4.2f;
    [SerializeField] float chaseHeight = 1.65f;
    readonly RaycastHit[] hits = new RaycastHit[32];
    Camera view;
    int mode;
    float orbitYaw, orbitPitch;
    Vector3 lastMouse;

    void Awake() { view = GetComponent<Camera>(); }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.C))
        {
            mode = (mode + 1) % 4;
            orbitYaw = orbitPitch = 0;
            if (visual) visual.SetView(mode);
        }
        if (mode == 0 && Input.GetMouseButton(1) && !Input.GetMouseButtonDown(1))
        {
            Vector3 delta = Input.mousePosition - lastMouse;
            orbitYaw += delta.x * .25f;
            orbitPitch = Mathf.Clamp(orbitPitch - delta.y * .25f, -25, 48);
        }
        lastMouse = Input.mousePosition;
        if (Input.GetKeyDown(KeyCode.Escape)) orbitYaw = orbitPitch = 0;
    }

    void LateUpdate()
    {
        if (!target) return;
        if (mode == 0)
        {
            Vector3 pivot = target.position + Vector3.up * 1.05f;
            Vector3 offset = Quaternion.Euler(orbitPitch, orbitYaw, 0)
                * new Vector3(0, chaseHeight - 1.05f, -chaseDistance);
            Vector3 desired = pivot + target.rotation * offset;
            Vector3 ray = desired - pivot;
            float distance = ray.magnitude;
            Vector3 direction = ray / Mathf.Max(distance, .001f);
            int count = Physics.SphereCastNonAlloc(pivot, .18f, direction, hits,
                distance, ~0, QueryTriggerInteraction.Ignore);
            float clearDistance = distance;
            for (int i = 0; i < count; i++)
            {
                var collider = hits[i].collider;
                if (!collider || (drive && drive.OwnsCollider(collider)) || collider.transform == target || collider.transform.IsChildOf(target)) continue;
                clearDistance = Mathf.Min(clearDistance, Mathf.Max(.35f, hits[i].distance - .12f));
            }
            // Follow the current rendered pose exactly. World-space damping
            // added several metres of lag at speed in the previous camera.
            transform.position = pivot + direction * clearDistance;
            Vector3 look = target.forward + Vector3.down * .17f;
            if (Mathf.Abs(orbitYaw) > .01f || Mathf.Abs(orbitPitch) > .01f)
                look = target.position + Vector3.up * 1.0f - transform.position;
            transform.rotation = Quaternion.LookRotation(look, Vector3.up);
        }
        else
        {
            // Hood view sits behind the popups with the hood in frame.
            Vector3 offset = mode == 1 ? new Vector3(0,1.10f,.20f)
                : mode == 2 ? new Vector3(0,.62f,1.94f) : new Vector3(-.34f,1.10f,.02f);
            Quaternion tilt = mode == 1 ? Quaternion.Euler(1.5f,0,0) : Quaternion.identity;
            transform.SetPositionAndRotation(target.TransformPoint(offset), target.rotation * tilt);
        }
        if (view && drive) view.fieldOfView = Mathf.Lerp(mode == 1 ? 72 : 75, mode == 1 ? 76 : 82, Mathf.Clamp01(drive.Speed / drive.maxSpeed));
    }
}



