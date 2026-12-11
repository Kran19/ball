using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace PlayzoBowling
{
    /// <summary>
    /// Developer-only 3D physics debug visualizer.
    /// Completely compiled out of release builds and disabled by default in Editor/Development builds.
    /// Toggle via Inspector or press F9 during development to inspect:
    /// - Ball sphere collider
    /// - Individual pin lower convex + upper capsule colliders
    /// - Collision contact points, normals, and impulse vectors
    /// - Rigid-body linear velocities
    /// - Individual pin states (Standing / Moving / Fallen / Swept)
    /// </summary>
    public sealed class BowlingPhysicsDebugger : MonoBehaviour
    {
        [Tooltip("Developer-only toggle (also toggled with F9 in Editor / Development builds). Always off in player builds.")]
        [SerializeField] private bool debugEnabled = false;

        private BowlingWorld world;
        private BowlingPhysics physics;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private static Material lineMat;
        private GUIStyle labelStyle;
        private GUIStyle hudStyle;

        public bool DebugEnabled
        {
            get => debugEnabled;
            set => debugEnabled = value;
        }
#endif

        public void Bind(BowlingWorld bowlingWorld, BowlingPhysics bowlingPhysics)
        {
            world = bowlingWorld;
            physics = bowlingPhysics;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F9))
                debugEnabled = !debugEnabled;
        }

        private void OnGUI()
        {
            if (!debugEnabled || world == null || world.AlleyCamera == null || !world.AlleyCamera.gameObject.activeInHierarchy)
                return;

            EnsureGuiStyles();

            Camera cam = world.AlleyCamera;
            BowlingPinBody[] pins = world.Pins;

            // Developer banner (top-left of screen, never shown in normal gameplay)
            BowlingContactBuffer buf = world.ContactBuffer;
            int ballContacts = buf != null ? buf.TotalBallPinContacts : 0;
            int pinContacts = buf != null ? buf.TotalPinPinContacts : 0;
            float maxImp = buf != null ? buf.MaxRecordedImpulse : 0f;
            Vector3 bv = (world.Ball != null && world.Ball.Body != null) ? world.Ball.Body.linearVelocity : Vector3.zero;

            GUI.Box(new Rect(10f, 10f, 290f, 82f),
                $"DEV PHYSICS DEBUG [F9]\n" +
                $"Ball Vel: {bv.magnitude:F2} m/s ({bv.x:F2}, {bv.y:F2}, {bv.z:F2})\n" +
                $"Standing: {world.CountStandingPins()}/10 | Gutter: {world.Ball?.EnteredGutter}\n" +
                $"Contacts: Ball-Pin={ballContacts} Pin-Pin={pinContacts} MaxJ={maxImp:F1} N*s",
                hudStyle);

            // World-to-screen pin state labels
            if (pins != null)
            {
                for (int i = 0; i < pins.Length; i++)
                {
                    BowlingPinBody pin = pins[i];
                    if (pin == null || !pin.gameObject.activeInHierarchy) continue;

                    Vector3 worldTop = pin.transform.position + Vector3.up * (BowlingPhysicsConfig.PinHeight + 0.10f);
                    Vector3 sp = cam.WorldToScreenPoint(worldTop);
                    if (sp.z <= 0.1f) continue;

                    float guiY = Screen.height - sp.y;
                    string stateStr = pin.State.ToString().ToUpperInvariant();
                    string txt = $"#{pin.Index + 1} {stateStr} ({pin.CurrentTiltDegrees:F0}d)";
                    if (pin.MaxImpulseThisShot > 0.05f)
                        txt += $"\nJ:{pin.MaxImpulseThisShot:F1}";

                    labelStyle.normal.textColor = GetPinStateColor(pin.State);
                    GUI.Label(new Rect(sp.x - 52f, guiY - 22f, 104f, 34f), txt, labelStyle);
                }
            }
        }

        private void OnRenderObject()
        {
            if (!debugEnabled || world == null || world.AlleyCamera == null || Camera.current != world.AlleyCamera)
                return;

            EnsureLineMaterial();
            lineMat.SetPass(0);

            GL.PushMatrix();
            GL.Begin(GL.LINES);

            // 1. Ball Sphere Collider + Velocity
            if (world.Ball != null && world.Ball.gameObject.activeInHierarchy)
            {
                Vector3 bp = world.Ball.transform.position;
                DrawGLWireSphere(bp, BowlingPhysicsConfig.BallRadius, Color.cyan);
                if (world.Ball.Body != null && !world.Ball.Body.isKinematic)
                {
                    Vector3 v = world.Ball.Body.linearVelocity;
                    if (v.sqrMagnitude > 0.01f)
                        DrawGLLine(bp, bp + v * 0.18f, Color.green);
                }
            }

            // 2. Individual Pin Colliders + Velocities
            BowlingPinBody[] pins = world.Pins;
            if (pins != null)
            {
                for (int i = 0; i < pins.Length; i++)
                {
                    BowlingPinBody pin = pins[i];
                    if (pin == null || !pin.gameObject.activeInHierarchy) continue;

                    Color c = GetPinStateColor(pin.State);
                    DrawGLPinColliders(pin, c);

                    if (pin.Body != null && pin.Body.linearVelocity.sqrMagnitude > 0.01f)
                    {
                        Vector3 com = pin.Body.worldCenterOfMass;
                        DrawGLLine(com, com + pin.Body.linearVelocity * 0.25f, Color.green);
                    }
                }
            }

            // 3. Collision Contact Points, Normals, and Contact Impulses
            BowlingContactBuffer buf = world.ContactBuffer;
            if (buf != null)
            {
                for (int i = 0; i < buf.Count; i++)
                {
                    BowlingContactRecord r = buf.Get(i);
                    // Contact point cross (magenta)
                    DrawGLCross(r.Point, 0.045f, Color.magenta);
                    // Contact normal (cyan)
                    DrawGLLine(r.Point, r.Point + r.Normal * 0.28f, Color.cyan);
                    // Contact impulse (yellow)
                    Vector3 impVec = r.Impulse * 0.06f;
                    if (impVec.magnitude > 0.75f) impVec = impVec.normalized * 0.75f;
                    DrawGLLine(r.Point, r.Point + impVec, Color.yellow);
                }
            }

            GL.End();
            GL.PopMatrix();
        }

        private void OnDrawGizmos()
        {
            if (!debugEnabled || world == null) return;

            // Ball collider + velocity
            if (world.Ball != null && world.Ball.gameObject.activeInHierarchy)
            {
                Gizmos.color = Color.cyan;
                Gizmos.DrawWireSphere(world.Ball.transform.position, BowlingPhysicsConfig.BallRadius);
                if (world.Ball.Body != null)
                {
                    Gizmos.color = Color.green;
                    Gizmos.DrawRay(world.Ball.transform.position, world.Ball.Body.linearVelocity * 0.2f);
                }
            }

            // Individual pin colliders + velocities + Scene View state labels
            BowlingPinBody[] pins = world.Pins;
            if (pins != null)
            {
                for (int i = 0; i < pins.Length; i++)
                {
                    BowlingPinBody pin = pins[i];
                    if (pin == null || !pin.gameObject.activeInHierarchy) continue;

                    Gizmos.color = GetPinStateColor(pin.State);
                    Matrix4x4 prev = Gizmos.matrix;
                    Gizmos.matrix = pin.transform.localToWorldMatrix;

                    if (pin.LowerCollider != null && pin.LowerCollider.sharedMesh != null)
                        Gizmos.DrawWireMesh(pin.LowerCollider.sharedMesh);

                    if (pin.UpperCollider != null)
                    {
                        Vector3 c = pin.UpperCollider.center;
                        float r = pin.UpperCollider.radius;
                        float halfH = Mathf.Max(0f, pin.UpperCollider.height * 0.5f - r);
                        Gizmos.DrawWireSphere(c + Vector3.up * halfH, r);
                        Gizmos.DrawWireSphere(c - Vector3.up * halfH, r);
                    }

                    Gizmos.matrix = prev;

                    if (pin.Body != null)
                    {
                        Gizmos.color = Color.green;
                        Gizmos.DrawRay(pin.Body.worldCenterOfMass, pin.Body.linearVelocity * 0.25f);
                    }

#if UNITY_EDITOR
                    Handles.Label(pin.transform.position + Vector3.up * (BowlingPhysicsConfig.PinHeight + 0.12f),
                        $"#{pin.Index + 1} {pin.State} ({pin.CurrentTiltDegrees:F0}°)");
#endif
                }
            }

            // Contact points, normals, and impulses
            BowlingContactBuffer buf = world.ContactBuffer;
            if (buf != null)
            {
                for (int i = 0; i < buf.Count; i++)
                {
                    BowlingContactRecord r = buf.Get(i);
                    Gizmos.color = Color.magenta;
                    Gizmos.DrawSphere(r.Point, 0.025f);
                    Gizmos.color = Color.cyan;
                    Gizmos.DrawRay(r.Point, r.Normal * 0.28f);
                    Gizmos.color = Color.yellow;
                    Gizmos.DrawRay(r.Point, Vector3.ClampMagnitude(r.Impulse * 0.06f, 0.75f));
                }
            }
        }

        private static Color GetPinStateColor(PinLifecycleState state)
        {
            switch (state)
            {
                case PinLifecycleState.Standing: return new Color(0.25f, 1f, 0.45f, 1f);
                case PinLifecycleState.Moving:   return new Color(1f, 0.85f, 0.2f, 1f);
                case PinLifecycleState.Fallen:   return new Color(1f, 0.3f, 0.3f, 1f);
                default:                         return Color.gray;
            }
        }

        private static void EnsureLineMaterial()
        {
            if (lineMat != null) return;
            Shader s = Shader.Find("Hidden/Internal-Colored");
            if (s == null) s = Shader.Find("Sprites/Default");
            lineMat = new Material(s) { hideFlags = HideFlags.HideAndDontSave };
            lineMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            lineMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            lineMat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
            lineMat.SetInt("_ZWrite", 0);
        }

        private void EnsureGuiStyles()
        {
            if (labelStyle == null)
            {
                labelStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 11,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter
                };
            }
            if (hudStyle == null)
            {
                hudStyle = new GUIStyle(GUI.skin.box)
                {
                    fontSize = 12,
                    alignment = TextAnchor.UpperLeft
                };
                hudStyle.normal.textColor = Color.white;
            }
        }

        private static void DrawGLLine(Vector3 a, Vector3 b, Color c)
        {
            GL.Color(c);
            GL.Vertex(a);
            GL.Vertex(b);
        }

        private static void DrawGLCross(Vector3 p, float size, Color c)
        {
            DrawGLLine(p - Vector3.right * size, p + Vector3.right * size, c);
            DrawGLLine(p - Vector3.up * size, p + Vector3.up * size, c);
            DrawGLLine(p - Vector3.forward * size, p + Vector3.forward * size, c);
        }

        private static void DrawGLWireSphere(Vector3 center, float radius, Color c)
        {
            const int segs = 20;
            for (int i = 0; i < segs; i++)
            {
                float a0 = (i / (float)segs) * Mathf.PI * 2f;
                float a1 = ((i + 1) / (float)segs) * Mathf.PI * 2f;
                float c0 = Mathf.Cos(a0) * radius, s0 = Mathf.Sin(a0) * radius;
                float c1 = Mathf.Cos(a1) * radius, s1 = Mathf.Sin(a1) * radius;

                DrawGLLine(center + new Vector3(c0, 0f, s0), center + new Vector3(c1, 0f, s1), c);
                DrawGLLine(center + new Vector3(c0, s0, 0f), center + new Vector3(c1, s1, 0f), c);
                DrawGLLine(center + new Vector3(0f, c0, s0), center + new Vector3(0f, c1, s1), c);
            }
        }

        private static void DrawGLPinColliders(BowlingPinBody pin, Color c)
        {
            Transform t = pin.transform;
            // Lower body rings: base (y=0, r=0.064), belly (y=0.252, r=0.121), waist (y=0.454, r=0.077)
            DrawGLPinRing(t, 0.00f, BowlingPhysicsConfig.PinBaseRadius, c);
            DrawGLPinRing(t, 0.252f, BowlingPhysicsConfig.PinBellyRadius, c);
            DrawGLPinRing(t, 0.454f, 0.077f, c);
            // Upper capsule rings: neck & head (r=0.068)
            DrawGLPinRing(t, 0.590f, 0.068f, c);
            DrawGLPinRing(t, 0.730f, 0.055f, c);

            // 4 vertical silhouette ribs
            for (int k = 0; k < 4; k++)
            {
                float ang = k * Mathf.PI * 0.5f;
                Vector3 dir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                Vector3 p0 = t.TransformPoint(dir * BowlingPhysicsConfig.PinBaseRadius);
                Vector3 p1 = t.TransformPoint(new Vector3(0f, 0.252f, 0f) + dir * BowlingPhysicsConfig.PinBellyRadius);
                Vector3 p2 = t.TransformPoint(new Vector3(0f, 0.454f, 0f) + dir * 0.077f);
                Vector3 p3 = t.TransformPoint(new Vector3(0f, 0.730f, 0f) + dir * 0.055f);
                DrawGLLine(p0, p1, c);
                DrawGLLine(p1, p2, c);
                DrawGLLine(p2, p3, c);
            }
        }

        private static void DrawGLPinRing(Transform t, float localY, float radius, Color c)
        {
            const int segs = 12;
            for (int i = 0; i < segs; i++)
            {
                float a0 = (i / (float)segs) * Mathf.PI * 2f;
                float a1 = ((i + 1) / (float)segs) * Mathf.PI * 2f;
                Vector3 p0 = t.TransformPoint(new Vector3(Mathf.Cos(a0) * radius, localY, Mathf.Sin(a0) * radius));
                Vector3 p1 = t.TransformPoint(new Vector3(Mathf.Cos(a1) * radius, localY, Mathf.Sin(a1) * radius));
                DrawGLLine(p0, p1, c);
            }
        }
#endif
    }
}
