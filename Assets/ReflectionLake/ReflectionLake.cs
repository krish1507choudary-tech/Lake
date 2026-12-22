using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

namespace ReflectionLakeGame
{
    [ExecuteAlways]
    public sealed class ReflectionLake : MonoBehaviour
    {
        [SerializeField] private Texture2D[] duskLayers = System.Array.Empty<Texture2D>();
        [SerializeField] private Material waterMaterial = null;
        [SerializeField] private Shader propShader = null;

        private const float Width = 960f, Scale = .01f, Step = 1f / 120f;
        private const float Body = 22f, Half = 7f;
        private readonly struct Ledge
        {
            public readonly float Left, Right, Height;
            public readonly int Worlds;
            public readonly bool Wall, Rock;
            public Ledge(float left, float right, float height, int worlds, bool wall, bool rock = false)
            {
                Left = left;
                Right = right;
                Height = height;
                Worlds = worlds;
                Wall = wall;
                Rock = rock;
            }
        }

        private readonly struct Marker
        {
            public readonly float X, Height;
            public readonly int World;
            public Marker(float x, float height, int world) { X = x; Height = height; World = world; }
        }

        private sealed class Crossing
        {
            public readonly string Name, Hint;
            public readonly Marker Exit;
            public readonly Marker[] Lights;
            public readonly Ledge[] Ledges;
            public Crossing(string name, string hint, Marker exit, Marker[] lights, Ledge[] ledges)
            {
                Name = name;
                Hint = hint;
                Exit = exit;
                Lights = lights;
                Ledges = ledges;
            }
        }
        private enum FerryState { Waiting, Approaching, Boarding, Crossing, Arrived }

        [System.Serializable]
        private sealed class CrossingView
        {
            public Transform root, traveler, reflection, ferry, ferryReflection, lantern;
            public Transform[] boots, lights;
        }

        [System.Serializable]
        private struct ForestLayer
        {
            public Transform layer;
            public float travel;
            public float origin;
        }

        [SerializeField, HideInInspector] private Transform sceneObjects;
        [SerializeField, HideInInspector] private Camera view;
        [SerializeField, HideInInspector] private MeshRenderer waterRenderer;
        [SerializeField, HideInInspector] private CrossingView[] crossingViews;
        [SerializeField, HideInInspector] private ForestLayer[] forestLayers;
        [SerializeField, HideInInspector] private AudioSource soundPlayer;
        [SerializeField, HideInInspector] private Text chapterText, sideText, statusText, counterText, endingText, nextText;
        [SerializeField, HideInInspector] private GameObject endingPanel;
        [SerializeField, HideInInspector] private Button hintButton, restartButton, nextButton;
        [SerializeField, HideInInspector] private Button[] chapterButtons;

        [System.Serializable]
        private sealed class PrototypeView
        {
            public SpriteRenderer traveler, echo, arch, ferry, ferryEcho, ripple, action, splash, bellRing, shadow;
        }

        [SerializeField] private PrototypeView[] prototypeViews = System.Array.Empty<PrototypeView>();
        [SerializeField] private Shader backdropCompositeShader = null;
        [SerializeField] private Sprite[] surfaceTraveler, reflectedTraveler, archUnlit, archLit;
        [SerializeField] private Sprite[] ferryFrames, rippleFrames, landingFrames, collectFrames, boardingFrames, splashFrames, bellFrames;
        [SerializeField] private AudioClip jumpSound, landSound, splashSound, collectSound, boardingSound, importedBellSound;

        private PrototypeView art;
        private Sprite[] actionFrames;
        private float walkDistance, actionStart, splashStart, bellStart;
        private bool walking;
        private readonly HashSet<Transform> checkedBackdrops = new();
        private readonly List<RenderTexture> backdropTextures = new();
        private readonly List<Material> backdropMaterials = new();
        private (int chapter, int world, int gathered, FerryState ferry, bool hint, bool complete, string status)? lastHud;
        private float lastAspect;

        private static Ledge Bank(float l, float r, int worlds = 3) => new(l, r, 25, worlds, true);
        private static Ledge Rock(float l, float r, float h) => new(l, r, h, 3, true, true);
        private static Ledge Shelf(float l, float r, float h, int worlds = 3) => new(l, r, h, worlds, false);
        private static readonly Crossing[] Crossings =
        {
            new("The hollow stone", "Dive beside the boulder, collect the light inside its reflection, then surface beyond it.",
                new(873, 25, 0), new Marker[] { new(475, 47, 1) },
                new[] { Bank(18, 942), Rock(407, 541, 131) }),
            new("The upside-down stair", "Dive on the left. Jump up each reflected ledge, cross the boulder, and reach the arch below.",
                new(873, 25, 1), new Marker[] { new(479, 156, 1) },
                new[] { Bank(18, 338), Bank(567, 942), Rock(364, 562, 133), Shelf(194, 260, 57, 2), Shelf(273, 345, 93, 2) }),
            new("Two pieces of moon", "Take the light on the surface shelf. Dive across the broken shore for the second light, then surface past the stone.",
                new(880, 25, 0), new Marker[] { new(212, 100, 0), new(606, 48, 1) },
                new[] { Rock(463, 539, 123), Bank(18, 310, 1), Shelf(145, 260, 76, 1), Bank(536, 942, 1), Bank(18, 688, 2), Bank(856, 942, 2) }),
            new("The Silent Bell", "Dive at the left bell and jump into its reflection to ring it. Surface and walk to the middle of the ferry.",
                new(877, 25, 0), System.Array.Empty<Marker>(),
                new[] { Bank(18, 270), Shelf(258, 352, 25), Bank(790, 942), Shelf(735, 805, 25) })
        };

        private readonly Dictionary<Color, Material> materials = new();
        private readonly List<Sprite> backdropSprites = new();
        private readonly List<ForestLayer> parallax = new();
        private readonly List<Transform> lightTokens = new();
        private Material lake;
        private Transform stage, player, echo, boat, boatEcho, gateLamp;
        private Transform[] legs;
        private AudioClip bellSound;
        private int chapter, world, destination, facing = 1, gathered;
        private float x, height, speed, accumulator, jumpBuffer, grace, diveTime, rippleAge, ferryX, ferryTime, berth;
        private bool grounded, complete, showHint, diving;
        private Marker checkpoint;
        private FerryState ferry;
        private string status;
        private Crossing Current => Crossings[chapter];
        private bool HasFerry => chapter == 3;

        private void Awake()
        {
            if (Application.IsPlaying(gameObject)) StartLake();
        }

        private void Start()
        {
            if (Application.IsPlaying(gameObject) && lake == null) StartLake();
        }

        private void StartLake()
        {
            if (sceneObjects == null) BuildHierarchy();
            lake = new Material(waterRenderer.sharedMaterial);
            waterRenderer.sharedMaterial = lake;
            if (prototypeViews.Length > 0)
            {
                var cameraData = view.GetUniversalAdditionalCameraData();
                cameraData.requiresColorOption = CameraOverrideOption.Off;
                cameraData.requiresDepthOption = CameraOverrideOption.Off;
            }
            if (importedBellSound == null) bellSound = CreateBell();
            for (int i = 0; i < chapterButtons.Length; i++)
            {
                int index = i;
                chapterButtons[i].onClick.AddListener(() => Load(index));
            }
            hintButton.onClick.AddListener(() => showHint = !showHint);
            restartButton.onClick.AddListener(() => Load(chapter));
            nextButton.onClick.AddListener(() => Load((chapter + 1) % Crossings.Length));
            Load(0);
        }

#if UNITY_EDITOR
        private void OnEnable()
        {
            if (!Application.IsPlaying(gameObject) && sceneObjects == null)
                EditorApplication.delayCall += BakeIfNeeded;
        }

        private void BakeIfNeeded()
        {
            if (this == null || EditorApplication.isPlayingOrWillChangePlaymode || BuildPipeline.isBuildingPlayer
                || sceneObjects != null || !gameObject.scene.IsValid() || !gameObject.scene.isLoaded
                || gameObject.scene.path != "Assets/Scenes/ReflectionLake.unity"
                || waterMaterial == null || propShader == null) return;
            BakeHierarchy();
        }

        [ContextMenu("Create editable lake hierarchy")]
        private void BakeHierarchy()
        {
            if (sceneObjects != null || Application.IsPlaying(gameObject)) return;
            bool save = !gameObject.scene.isDirty;
            BuildHierarchy();
            PersistSceneArt();
            EditorUtility.SetDirty(this);
            EditorSceneManager.MarkSceneDirty(gameObject.scene);
            if (save) EditorSceneManager.SaveScene(gameObject.scene);
        }

        [MenuItem("Tools/Reflection Lake/Open Editable Scene")]
        private static void OpenEditableScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode
                || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene("Assets/Scenes/ReflectionLake.unity");
            var lakeScene = FindAnyObjectByType<ReflectionLake>();
            if (lakeScene == null) return;
            if (lakeScene.sceneObjects == null) lakeScene.BakeHierarchy();
            Selection.activeGameObject = lakeScene.sceneObjects.gameObject;
        }

        private void PersistSceneArt()
        {
            const string path = "Assets/ReflectionLake/Scene Art.asset";
            var container = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (container == null)
            {
                container = new Material(propShader) { name = "Reflection Lake scene art" };
                AssetDatabase.CreateAsset(container, path);
            }
            foreach (var material in materials.Values)
                if (!EditorUtility.IsPersistent(material)) AssetDatabase.AddObjectToAsset(material, container);
            foreach (var sprite in backdropSprites)
                if (!EditorUtility.IsPersistent(sprite)) AssetDatabase.AddObjectToAsset(sprite, container);
            AssetDatabase.SaveAssets();
            materials.Clear();
            backdropSprites.Clear();
        }
#endif

        private void BuildHierarchy()
        {
            sceneObjects = Group("Lake Scene", transform, Vector3.zero);
            view = Group("Side-view Camera", sceneObjects, Vector3.zero).gameObject.AddComponent<Camera>();
            view.transform.position = new Vector3(0, 0, -10);
            view.orthographic = true;
            view.orthographicSize = 2.77f;
            view.clearFlags = CameraClearFlags.SolidColor;
            view.backgroundColor = new Color(.055f, .086f, .13f);
            view.tag = "MainCamera";
            view.gameObject.AddComponent<AudioListener>();
            var lighting = Group("Lighting", sceneObjects, Vector3.zero);
            var sun = Group("Dusk Key Light", lighting, Vector3.zero).gameObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.transform.rotation = Quaternion.Euler(38, -34, 0);
            sun.color = new Color(1, .83f, .72f);
            sun.intensity = 1.7f;
            var fill = Group("Lake Fill Light", lighting, Vector3.zero).gameObject.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.transform.rotation = Quaternion.Euler(-30, 32, 0);
            fill.color = new Color(.55f, .76f, 1);
            fill.intensity = .85f;
            soundPlayer = Group("Bell Audio", sceneObjects, Vector3.zero).gameObject.AddComponent<AudioSource>();
            soundPlayer.playOnAwake = false;
            BuildBackdrop();
            BuildWater();
            BuildHud();
            var chapters = Group("Crossings", sceneObjects, Vector3.zero);
            crossingViews = new CrossingView[Crossings.Length];
            for (int i = 0; i < crossingViews.Length; i++)
            {
                chapter = i;
                BuildCrossing(chapters);
                stage.gameObject.SetActive(i == 0);
            }
        }

        private static Vector3 At(float x, float h, int side, float depth = 0) =>
            new((x - Width * .5f) * Scale, h * Scale * (side == 0 ? 1 : -1), depth);

        private void BuildBackdrop()
        {
            parallax.Clear();
            var forest = Group("Forest", sceneObjects, Vector3.zero);
            var above = Group("Surface Layers", forest, Vector3.zero);
            var below = Group("Reflection Layers", forest, Vector3.zero);
            for (int i = 0; i < duskLayers.Length; i++)
            {
                var image = duskLayers[i];
                if (image == null) continue;
                var sprite = Sprite.Create(image, new Rect(0, 0, image.width, image.height), new Vector2(.5f, 0), 100);
                sprite.name = image.name;
                backdropSprites.Add(sprite);
                for (int side = 0; side < 2; side++)
                {
                    var renderer = Group(image.name, side == 0 ? above : below, Vector3.zero).gameObject.AddComponent<SpriteRenderer>();
                    renderer.transform.localPosition = new Vector3(0, 0, 5 - i * .35f);
                    renderer.transform.localScale = new Vector3(1020f / image.width, (side == 0 ? 230f : -230f) / image.height, 1);
                    renderer.sprite = sprite;
                    renderer.sortingOrder = i - 20;
                    parallax.Add(new ForestLayer
                    {
                        layer = renderer.transform, travel = .055f * i, origin = renderer.transform.localPosition.x
                    });
                    if (side == 1) renderer.color = new Color(.51f, .68f, .81f);
                }
            }
            forestLayers = parallax.ToArray();
        }

        private void BuildWater()
        {
            var plane = GameObject.CreatePrimitive(PrimitiveType.Quad);
            plane.name = "Waterline and Translucent Depth";
            RemoveCollider(plane);
            plane.transform.SetParent(Group("Water", sceneObjects, Vector3.zero), false);
            plane.transform.localPosition = new Vector3(0, -1.10f, 1.35f);
            plane.transform.localScale = new Vector3(9.6f, 2.27f, 1);
            waterRenderer = plane.GetComponent<MeshRenderer>();
            waterRenderer.sharedMaterial = waterMaterial;
        }

        private Material Paint(Color color)
        {
            if (materials.TryGetValue(color, out var material)) return material;
            material = new Material(propShader);
            material.name = "Lake " + ColorUtility.ToHtmlStringRGB(color);
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", .25f);
            materials.Add(color, material);
            return material;
        }

        private Transform Shape(Transform parent, string name, PrimitiveType type, Vector3 position, Vector3 size, Color color)
        {
            var shape = GameObject.CreatePrimitive(type);
            shape.name = name;
            RemoveCollider(shape);
            shape.transform.SetParent(parent, false);
            shape.transform.localPosition = position;
            shape.transform.localScale = size;
            shape.GetComponent<MeshRenderer>().sharedMaterial = Paint(color);
            return shape.transform;
        }

        private void RemoveCollider(GameObject shape)
        {
            ReleaseTransientObject(shape.GetComponent<Collider>());
        }

        private Transform Group(string name, Transform parent, Vector3 position)
        {
            var root = new GameObject(name).transform;
            root.SetParent(parent, false);
            root.localPosition = position;
            return root;
        }

        private void BuildCrossing(Transform chapters)
        {
            stage = Group($"{chapter + 1}. {Current.Name}", chapters, Vector3.zero);
            lightTokens.Clear();
            var surface = Group("Surface Terrain", stage, Vector3.zero);
            var reflected = Group("Reflection Terrain", stage, Vector3.zero);
            foreach (var ledge in Current.Ledges)
                for (int side = 0; side < 2; side++)
                    if (Exists(ledge, side)) BuildLedge(ledge, side, side == 0 ? surface : reflected);
            var markers = Group("Lake Lights", stage, Vector3.zero);
            foreach (var token in Current.Lights)
                lightTokens.Add(BuildLight(token, markers));
            BuildGate();
            player = BuildCharacter(stage, false);
            player.localPosition = At(69, 25, 0, -.60f);
            echo = BuildCharacter(stage, true);
            echo.localPosition = At(69, 25, 1, -.46f);
            echo.localRotation = Quaternion.Euler(0, 0, 180);
            boat = boatEcho = null;
            if (HasFerry)
            {
                BuildFerryScene();
                boat.localPosition = At(695, 25, 0, .04f);
                boatEcho.localPosition = At(695, 25, 1, .51f);
                boatEcho.localRotation = Quaternion.Euler(0, 0, 180);
            }
            crossingViews[chapter] = new CrossingView
            {
                root = stage, traveler = player, reflection = echo, ferry = boat, ferryReflection = boatEcho,
                lantern = gateLamp, boots = legs, lights = lightTokens.ToArray()
            };
        }

        private void Load(int index)
        {
            foreach (var crossing in crossingViews) crossing.root.gameObject.SetActive(false);
            chapter = index;
            var scene = crossingViews[index];
            art = index < prototypeViews.Length ? prototypeViews[index] : null;
            if (art != null)
            {
                art.action.enabled = art.splash.enabled = art.bellRing.enabled = art.ripple.enabled = false;
                actionFrames = null;
                walking = false;
                walkDistance = 0;
                actionStart = splashStart = bellStart = float.NegativeInfinity;
            }
            stage = scene.root;
            stage.gameObject.SetActive(true);
            if (art != null) CompositeBackdrop(stage);
            player = scene.traveler;
            echo = scene.reflection;
            boat = scene.ferry;
            boatEcho = scene.ferryReflection;
            legs = scene.boots;
            gateLamp = scene.lantern;
            lightTokens.Clear();
            lightTokens.AddRange(scene.lights);
            foreach (var lightToken in lightTokens) lightToken.gameObject.SetActive(true);
            x = 69;
            height = 25;
            speed = accumulator = jumpBuffer = grace = diveTime = ferryTime = 0;
            rippleAge = 2;
            world = gathered = 0;
            facing = 1;
            grounded = true;
            complete = showHint = diving = false;
            checkpoint = new Marker(x, height, world);
            ferry = FerryState.Waiting;
            ferryX = 695;
            status = HasFerry ? "The old bell has lost its voice." : "Collect the lake lights and find the lantern arch.";

            Pose();
            RefreshHud();
        }

        private static bool Exists(Ledge ledge, int side) => (ledge.Worlds & (1 << side)) != 0;
        private static bool Solid(Ledge ledge, int side) => ledge.Wall && (!ledge.Rock || side == 0);
        private static bool Overlaps(Ledge ledge, float px) => px + Half > ledge.Left && px - Half < ledge.Right;

        private void BuildLedge(Ledge l, int side, Transform parent)
        {
            float span = (l.Right - l.Left) * Scale;
            float h = l.Height * Scale;
            var root = Group(l.Rock ? "Boulder" : l.Wall ? "Shore" : "Ledge", parent, At((l.Left + l.Right) / 2, l.Height, side, .15f));
            root.localRotation = Quaternion.Euler(0, 0, side == 0 ? 0 : 180);
            Color stone = side == 0 ? new Color(.22f, .23f, .30f) : new Color(.13f, .28f, .33f);
            Color edge = side == 0 ? new Color(.55f, .53f, .39f) : new Color(.31f, .61f, .59f);
            if (l.Rock && side == 1)
            {
                Shape(root, "Hollow reflected ledge", PrimitiveType.Cube, new Vector3(0, -.038f, 0), new Vector3(span, .076f, .61f), edge);
                for (int i = -1; i <= 1; i += 2)
                    Shape(root, "Stone rim", PrimitiveType.Sphere, new Vector3(i * span * .41f, -h * .5f, .28f), new Vector3(span * .16f, h, .21f), stone);
                return;
            }
            float thickness = l.Rock ? h : l.Wall ? .24f : .11f;
            Shape(root, "Stone body", PrimitiveType.Cube, new Vector3(0, -thickness * .5f, .07f), new Vector3(span, thickness, .73f), stone);
            for (int i = 0, count = Mathf.CeilToInt(span / .32f); i < count; i++)
            {
                float t = (i + .5f) / count;
                var slab = Shape(root, "Weathered stone", PrimitiveType.Cube,
                    new Vector3((t - .5f) * span, -thickness * (.42f + .09f * Mathf.Sin(i * 2.1f)), -.32f),
                    new Vector3(span / count * .91f, thickness * .7f, .13f),
                    Color.Lerp(stone, edge, .09f + .17f * (.5f + .5f * Mathf.Sin(i * 6.1f))));
                slab.localRotation = Quaternion.Euler(0, 0, Mathf.Sin(i * 7.2f) * 6);
            }
            Shape(root, "Walkable edge", PrimitiveType.Cube, new Vector3(0, -.021f, -.01f), new Vector3(span, .042f, .82f), edge);
        }

        private Transform BuildLight(Marker m, Transform parent)
        {
            var root = Group(m.World == 0 ? "Surface Light" : "Reflected Light", parent, At(m.X, m.Height, m.World, -.61f));
            var crystal = Shape(root, "Light crystal", PrimitiveType.Cube, Vector3.zero, new Vector3(.105f, .105f, .10f),
                m.World == 0 ? new Color(1, .81f, .44f) : new Color(.48f, 1, .86f));
            crystal.localRotation = Quaternion.Euler(15, 15, 45);
            return root;
        }

        private void BuildGate()
        {
            Marker m = Current.Exit;
            var root = Group("Lantern arch", stage, At(m.X, m.Height, m.World, -.27f));
            root.localRotation = Quaternion.Euler(0, 0, m.World == 0 ? 0 : 180);
            var brass = new Color(.57f, .39f, .23f);
            for (int i = -1; i <= 1; i += 2)
            {
                Shape(root, "Arch post", PrimitiveType.Cube, new Vector3(i * .14f, .13f, 0), new Vector3(.045f, .26f, .12f), brass);
                var shoulder = Shape(root, "Arch roof", PrimitiveType.Cube, new Vector3(i * .074f, .291f, 0), new Vector3(.17f, .045f, .12f), brass);
                shoulder.localRotation = Quaternion.Euler(0, 0, i * -26);
            }
            gateLamp = Shape(root, "Lantern", PrimitiveType.Sphere, new Vector3(0, .225f, -.025f), new Vector3(.073f, .105f, .07f), brass);
        }

        private Transform BuildCharacter(Transform parent, bool ghost)
        {
            var root = Group(ghost ? "Echo" : "Traveler", parent, Vector3.zero);
            var coat = ghost ? new Color(.22f, .57f, .60f) : new Color(.92f, .30f, .19f);
            var boot = new Color(.11f, .18f, .25f);
            var feet = new Transform[2];
            for (int i = 0; i < 2; i++)
                feet[i] = Shape(root, "Boot", PrimitiveType.Capsule, new Vector3((i * 2 - 1) * .036f, .043f, 0), new Vector3(.045f, .047f, .045f), boot);
            Shape(root, "Coat", PrimitiveType.Capsule, new Vector3(0, .135f, 0), new Vector3(.143f, .092f, .102f), coat);
            Shape(root, "Face", PrimitiveType.Sphere, new Vector3(.014f, .247f, -.007f), new Vector3(.105f, .108f, .105f), ghost ? coat : new Color(.98f, .69f, .44f));
            Shape(root, "Cap", PrimitiveType.Sphere, new Vector3(-.008f, .29f, .002f), new Vector3(.123f, .073f, .124f), new Color(.15f, .47f, .54f));
            var scarf = Shape(root, "Scarf", PrimitiveType.Cube, new Vector3(-.084f, .204f, 0), new Vector3(.15f, .033f, .048f), coat);
            scarf.localRotation = Quaternion.Euler(0, 0, 16);
            if (!ghost) legs = feet;
            return root;
        }

        private void BuildFerryScene()
        {
            for (int side = 0; side < 2; side++)
            {
                var bell = Group("Jetty bell", stage, At(237, 25, side, -.2f));
                bell.localRotation = Quaternion.Euler(0, 0, side == 0 ? 0 : 180);
                var wood = new Color(.39f, .26f, .20f);
                Shape(bell, "Bell post", PrimitiveType.Cube, new Vector3(-.21f, .38f), new Vector3(.065f, .76f, .13f), wood);
                Shape(bell, "Bell beam", PrimitiveType.Cube, new Vector3(-.085f, .80f), new Vector3(.34f, .075f, .13f), wood);
                var bronze = side == 0 ? new Color(.36f, .26f, .2f) : new Color(.44f, .79f, .64f);
                Shape(bell, "Bell crown", PrimitiveType.Sphere, new Vector3(0, .645f), new Vector3(.206f, .226f, .21f), bronze);
                Shape(bell, "Bell skirt", PrimitiveType.Cylinder, new Vector3(0, .59f), new Vector3(.23f, .029f, .23f), bronze);
            }
            boat = BuildBoat(false);
            boatEcho = BuildBoat(true);
        }

        private Transform BuildBoat(bool reflected)
        {
            var root = Group(reflected ? "Ferry reflection" : "Ferry", stage, Vector3.zero);
            var hull = reflected ? new Color(.17f, .34f, .37f) : new Color(.43f, .24f, .16f);
            Shape(root, "Wooden hull", PrimitiveType.Sphere, new Vector3(0, -.1f, 0), new Vector3(1.15f, .245f, .62f), hull);
            Shape(root, "Ferry deck", PrimitiveType.Cube, Vector3.zero, new Vector3(1, .034f, .54f), Color.Lerp(hull, Color.white, .2f));
            Shape(root, "Cabin", PrimitiveType.Cube, new Vector3(.20f, .125f, .12f), new Vector3(.32f, .24f, .28f), hull);
            Shape(root, "Cabin lamp", PrimitiveType.Sphere, new Vector3(.18f, .15f, -.025f), new Vector3(.089f, .089f, .06f), new Color(1, .72f, .36f));
            return root;
        }

        private void Update()
        {
            if (!Application.IsPlaying(gameObject) || lake == null) return;
            float aspect = view.aspect;
            if (!Mathf.Approximately(lastAspect, aspect))
            {
                view.orthographicSize = Mathf.Max(2.39f, 4.92f / aspect);
                lastAspect = aspect;
            }
            var keys = Keyboard.current;
            if (keys != null)
            {
                if (keys.rKey.wasPressedThisFrame) Load(chapter);
                if (keys.hKey.wasPressedThisFrame) showHint = !showHint;
                if (keys.spaceKey.wasPressedThisFrame) Dive();
                if (keys.wKey.wasPressedThisFrame || keys.upArrowKey.wasPressedThisFrame) jumpBuffer = .14f;
            }
            var pad = Gamepad.current;
            if (pad != null && pad.buttonSouth.wasPressedThisFrame) jumpBuffer = .14f;
            if (pad != null && pad.buttonWest.wasPressedThisFrame) Dive();
            int dir = 0;
            if (keys != null)
            {
                if (keys.leftArrowKey.isPressed || keys.aKey.isPressed) dir--;
                if (keys.rightArrowKey.isPressed || keys.dKey.isPressed) dir++;
            }
            if (pad != null && dir == 0)
            {
                float stick = pad.leftStick.x.ReadValue();
                dir = stick < -.35f || pad.dpad.left.isPressed ? -1 : stick > .35f || pad.dpad.right.isPressed ? 1 : 0;
            }
            accumulator += Mathf.Min(Time.deltaTime, .065f);
            while (accumulator >= Step)
            {
                Tick(dir, Step);
                accumulator -= Step;
            }
            Pose();
            RefreshHud();
        }

        private void Dive()
        {
            if (complete || diving || (HasFerry && ferry == FerryState.Crossing)) return;
            destination = 1 - world;
            foreach (var ledge in Current.Ledges)
            {
                if (!Exists(ledge, destination) || !Solid(ledge, destination) || !Overlaps(ledge, x)
                    || height >= ledge.Height - .1f || height + Body <= 0) continue;
                status = "Solid stone on the other side. Walk clear to cross.";
                return;
            }
            diving = true;
            diveTime = speed = jumpBuffer = grace = 0;
            Ripple(x);
            status = destination == 1 ? "Gravity pulls upward in the reflection." : "Gravity pulls downward on the surface.";
        }

        private void Tick(int dir, float dt)
        {
            rippleAge += dt;
            if (complete) return;
            if (HasFerry && AdvanceFerry(dt)) return;
            if (diving)
            {
                float beforeDive = diveTime;
                diveTime += dt;
                if (art != null && beforeDive < .20f && diveTime >= .20f)
                {
                    splashStart = Time.time;
                    PlaceEffect(art.splash, x, 0, destination, destination == 0);
                    PlayClip(splashSound);
                }
                if (diveTime >= .4f)
                {
                    world = destination;
                    grounded = diving = false;
                }
                return;
            }
            grace = grounded ? .09f : Mathf.Max(0, grace - dt);
            if (grace > 0 && jumpBuffer > 0)
            {
                speed = 348;
                grounded = false;
                grace = jumpBuffer = 0;
                PlayClip(jumpSound);
            }
            jumpBuffer = Mathf.Max(0, jumpBuffer - dt);
            float beforeMove = x;
            Move(dir, dt);
            float moved = Mathf.Abs(x - beforeMove);
            walking = grounded && moved > .001f;
            if (walking) walkDistance += moved;
            if (height < -38)
            {
                x = checkpoint.X;
                height = checkpoint.Height;
                world = checkpoint.World;
                speed = jumpBuffer = 0;
                grounded = true;
                status = "The lake returned you to your last foothold.";
                return;
            }
            if (HasFerry) InteractWithFerry();
            for (int i = 0; i < Current.Lights.Length; i++)
            {
                Marker m = Current.Lights[i];
                if (!lightTokens[i].gameObject.activeSelf || m.World != world || Mathf.Abs(m.X - x) >= 18
                    || Mathf.Abs(height + Body * .65f - m.Height) >= 23) continue;
                lightTokens[i].gameObject.SetActive(false);
                gathered++;
                PlayAction(collectFrames, m.X, m.Height, m.World, false);
                PlayClip(collectSound);
                status = gathered == Current.Lights.Length ? "All lights found. Follow the lantern arch." : "Lake light gathered.";
            }
            Marker exit = Current.Exit;
            if (grounded && exit.World == world && Mathf.Abs(exit.X - x) < 20 && Mathf.Abs(exit.Height - height) < 7
                && gathered == Current.Lights.Length && (!HasFerry || ferry == FerryState.Arrived))
            {
                complete = true;
                status = HasFerry ? "The last ferry home." : "A light carried home.";
            }
        }

        private void Move(int dir, float dt)
        {
            if (dir != 0)
            {
                facing = dir;
                float nx = Mathf.Clamp(x + dir * 175 * dt, 15, Width - 15);
                foreach (var l in Current.Ledges)
                {
                    if (!Exists(l, world) || !Solid(l, world) || height >= l.Height - .1f || height + Body <= 0) continue;
                    if (dir > 0 && x + Half <= l.Left + .01f && nx + Half > l.Left) nx = l.Left - Half;
                    if (dir < 0 && x - Half >= l.Right - .01f && nx - Half < l.Right) nx = l.Right + Half;
                }
                x = nx;
            }
            speed -= 950 * dt;
            float next = height + speed * dt;
            Ledge? landing = null;
            if (speed <= 0)
            {
                foreach (var l in Current.Ledges)
                    if (Exists(l, world) && CanLand(l, next) && (landing == null || l.Height > landing.Value.Height))
                        landing = l;
            }
            if (landing.HasValue)
            {
                var l = landing.Value;
                if (speed < -120)
                {
                    PlayAction(landingFrames, x, l.Height, world, world == 1);
                    PlayClip(landSound);
                }
                height = l.Height;
                grounded = true;
                speed = 0;
                if (x > l.Left + Half + 2 && x < l.Right - Half - 2) checkpoint = new Marker(x, height, world);
            }
            else if (speed <= 0 && HasFerry && world == 0 && (ferry == FerryState.Boarding || ferry == FerryState.Arrived)
                && CanLand(Shelf(ferryX - 50, ferryX + 50, 25), next))
            {
                height = 25;
                grounded = true;
                speed = 0;
            }
            else
            {
                height = next;
                grounded = false;
            }
        }

        private bool CanLand(Ledge l, float next) => Overlaps(l, x) && height >= l.Height - .15f && next <= l.Height;

        private bool AdvanceFerry(float dt)
        {
            bool riding = ferry == FerryState.Crossing;
            if (!riding && ferry != FerryState.Approaching) return false;
            ferryTime += dt;
            float t = Mathf.Clamp01(ferryTime / (riding ? 4.8f : 4.2f));
            ferryX = Mathf.SmoothStep(riding ? 391 : 695, riding ? 695 : 391, t);
            if (riding)
            {
                x = ferryX + berth;
                height = 25;
                speed = 0;
                grounded = true;
            }
            if (t >= 1)
            {
                ferry = riding ? FerryState.Arrived : FerryState.Boarding;
                status = riding ? "Walk onto the far bank to reach the lantern." : "Surface and step into the middle of the ferry.";
                if (riding) checkpoint = new Marker(751, 25, 0);
            }
            return riding;
        }

        private void InteractWithFerry()
        {
            if (ferry == FerryState.Waiting && world == 1 && speed > 0 && Mathf.Abs(x - 237) < 24
                && height + Body >= 75 && height + Body <= 109)
            {
                ferry = FerryState.Approaching;
                ferryTime = 0;
                Ripple(237);
                PlayClip(importedBellSound != null ? importedBellSound : bellSound);
                if (art != null)
                {
                    bellStart = Time.time;
                    PlaceEffect(art.bellRing, 237, 91, 1, false);
                }
                status = "The bell rings. The ferryman pushes off.";
            }
            if (ferry == FerryState.Boarding && world == 0 && grounded && Mathf.Abs(height - 25) < 1 && Mathf.Abs(x - ferryX) < 19)
            {
                berth = x - ferryX;
                ferry = FerryState.Crossing;
                ferryTime = 0;
                jumpBuffer = 0;
                PlayAction(boardingFrames, x, height, 0, false);
                PlayClip(boardingSound);
                status = "The ferryman takes up his oar.";
            }
        }

        private void Ripple(float where)
        {
            rippleAge = 0;
            if (art == null) lake.SetFloat("_RippleX", where / Width);
            else PlaceEffect(art.ripple, where, 0, 0, false);
        }

        private void PlayClip(AudioClip clip)
        {
            if (clip != null && soundPlayer != null) soundPlayer.PlayOneShot(clip);
        }

        private static void PlaceEffect(SpriteRenderer effect, float atX, float atHeight, int side, bool reflected)
        {
            effect.transform.localPosition = At(atX, atHeight, side, -.72f);
            effect.flipY = reflected;
        }

        private void PlayAction(Sprite[] frames, float atX, float atHeight, int side, bool reflected)
        {
            if (art == null) return;
            actionFrames = frames;
            actionStart = Time.time;
            PlaceEffect(art.action, atX, atHeight, side, reflected);
        }

        private static void ShowFrame(SpriteRenderer renderer, Sprite[] frames, float age, float fps)
        {
            bool active = frames != null && age >= 0 && age * fps < frames.Length;
            if (renderer.enabled != active) renderer.enabled = active;
            if (active) renderer.sprite = frames[Mathf.FloorToInt(age * fps)];
        }

        private void CompositeBackdrop(Transform crossing)
        {
            if (backdropCompositeShader == null || !backdropCompositeShader.isSupported
                || !checkedBackdrops.Add(crossing)) return;
            var group = crossing.Find("Prototype Background");
            if (group == null || group.childCount != 10) return;
            var layers = group.GetComponentsInChildren<SpriteRenderer>();
            if (layers.Length != 10) return;
            System.Array.Sort(layers, (a, b) => a.sortingOrder.CompareTo(b.sortingOrder));
            var first = layers[0];
            if (first.sprite == null) return;
            Texture2D source = first.sprite.texture;
            Vector2 size = first.sprite.rect.size / first.sprite.pixelsPerUnit;
            foreach (var layer in layers)
            {
                // Keep rendering the individual sprites when their arrangement or import settings differ.
                var sprite = layer.sprite;
                if (!layer.enabled || layer.transform.parent != group || sprite == null
                    || layer.color != Color.white || layer.flipX || layer.flipY
                    || layer.drawMode != SpriteDrawMode.Simple || layer.maskInteraction != SpriteMaskInteraction.None
                    || layer.sharedMaterial != first.sharedMaterial || layer.sortingLayerID != first.sortingLayerID
                    || layer.transform.localPosition != first.transform.localPosition
                    || layer.transform.localRotation != first.transform.localRotation
                    || layer.transform.localScale != first.transform.localScale
                    || sprite.pixelsPerUnit != first.sprite.pixelsPerUnit || sprite.pivot != first.sprite.pivot
                    || sprite.rect != new Rect(0, 0, source.width, source.height)
                    || sprite.texture.width != source.width || sprite.texture.height != source.height
                    || sprite.texture.filterMode != source.filterMode || sprite.packed
                    || layer.HasPropertyBlock()) return;
            }
            for (int i = 1; i < layers.Length; i++)
                if (layers[i].sortingOrder != first.sortingOrder + i) return;

            var baked = new RenderTexture(source.width, source.height, 0, RenderTextureFormat.ARGB32)
            {
                name = crossing.name + " backdrop", filterMode = source.filterMode, wrapMode = TextureWrapMode.Clamp
            };
            if (!baked.Create())
            {
                ReleaseTransientObject(baked);
                return;
            }
            var material = new Material(backdropCompositeShader);
            for (int i = 0; i < layers.Length; i++) material.SetTexture("_Layer" + i, layers[i].sprite.texture);
            var previousTarget = RenderTexture.active;
            bool previousSrgb = GL.sRGBWrite;
            try
            {
                GL.sRGBWrite = baked.sRGB;
                Graphics.Blit(null, baked, material, 0);
            }
            finally
            {
                GL.sRGBWrite = previousSrgb;
                RenderTexture.active = previousTarget;
            }
            material.SetTexture("_Backdrop", baked);
            backdropTextures.Add(baked);
            backdropMaterials.Add(material);

            var quad = Group("Batched Backdrop (Play Mode)", group, first.transform.localPosition);
            quad.localRotation = first.transform.localRotation;
            Vector3 scale = first.transform.localScale;
            Vector2 center = (first.sprite.rect.size * .5f - first.sprite.pivot) / first.sprite.pixelsPerUnit;
            quad.localPosition += quad.localRotation * Vector3.Scale(new Vector3(center.x, center.y), scale);
            quad.localScale = new Vector3(size.x * scale.x, size.y * scale.y, 1);
            quad.gameObject.AddComponent<MeshFilter>().sharedMesh = waterRenderer.GetComponent<MeshFilter>().sharedMesh;
            var renderer = quad.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.sortingLayerID = first.sortingLayerID;
            renderer.sortingOrder = first.sortingOrder;
            foreach (var layer in layers) layer.enabled = false;
        }

        private void Pose()
        {
            if (art == null)
            {
                lake.SetFloat("_RippleAge", rippleAge);
                float travel = .5f - x / Width;
                foreach (var layer in forestLayers)
                {
                    var offset = layer.layer.localPosition;
                    offset.x = layer.origin + travel * layer.travel;
                    layer.layer.localPosition = offset;
                }
            }
            float turn = diving ? Mathf.SmoothStep(0, 1, diveTime / .4f) : 0;
            player.localPosition = At(x, height * (1 - 2 * turn), world, -.60f);
            echo.gameObject.SetActive(!diving);
            echo.localPosition = At(x, height, 1 - world, -.46f);
            if (art == null)
            {
                player.localRotation = Quaternion.Euler(0, facing == 1 ? 0 : 180, (world == 0 ? 0 : 180) + turn * 180);
                echo.localRotation = Quaternion.Euler(0, facing == 1 ? 0 : 180, world == 0 ? 180 : 0);
                foreach (var leg in legs)
                {
                    float swing = x == previousX || !grounded || diving ? 0 : Mathf.Sin(Time.time * 19) * 29 * Mathf.Sign(leg.localPosition.x);
                    leg.localRotation = Quaternion.Euler(0, 0, swing);
                }
                previousX = x;
            }
            for (int i = 0; i < lightTokens.Count; i++)
            {
                var m = Current.Lights[i];
                lightTokens[i].localPosition = At(m.X, m.Height + 2 * Mathf.Sin(Time.time * 2 + i), m.World, -.61f);
                if (art == null) lightTokens[i].localRotation = Quaternion.Euler(0, Time.time * 65, 0);
            }
            bool unlocked = gathered == Current.Lights.Length && (!HasFerry || ferry == FerryState.Arrived);
            if (art == null) gateLamp.GetComponent<MeshRenderer>().sharedMaterial = Paint(unlocked ? new Color(1, .78f, .34f) : new Color(.35f, .32f, .25f));
            if (HasFerry)
            {
                boat.localPosition = At(ferryX, 25, 0, .04f);
                boatEcho.localPosition = At(ferryX, 25, 1, .51f);
                boatEcho.localRotation = Quaternion.Euler(0, 0, 180);
            }
            if (art != null) PosePrototypeArt(turn, unlocked);
        }

        private void PosePrototypeArt(float diveProgress, bool unlocked)
        {
            int walkFrame = walking && grounded && !diving && !complete && (!HasFerry || ferry != FerryState.Crossing)
                ? 1 + Mathf.FloorToInt(walkDistance / 12) % (surfaceTraveler.Length - 1) : 0;
            art.traveler.sprite = (world == 0 ? surfaceTraveler : reflectedTraveler)[walkFrame];
            art.echo.sprite = (world == 0 ? reflectedTraveler : surfaceTraveler)[0];
            player.localRotation = Quaternion.Euler(0, 0, diveProgress * (world == 0 ? -180 : 180));
            echo.localRotation = Quaternion.identity;
            art.traveler.flipX = art.echo.flipX = facing < 0;
            art.shadow.enabled = grounded && !diving;
            art.shadow.transform.localPosition = At(x, height, world, -.49f);
            art.arch.sprite = (unlocked ? archLit : archUnlit)[Current.Exit.World];
            if (HasFerry)
            {
                bool moving = ferry == FerryState.Approaching || ferry == FerryState.Crossing;
                int direction = ferry == FerryState.Approaching ? -1 : 1;
                int frame = moving ? 1 + Mathf.FloorToInt(ferryTime * 12) % (ferryFrames.Length - 1) : 0;
                art.ferry.sprite = art.ferryEcho.sprite = ferryFrames[frame];
                art.ferry.flipX = art.ferryEcho.flipX = direction < 0;
                boatEcho.localRotation = Quaternion.identity;
                // The idle and rowing canvases have different deck anchors.
                float xOffset = (moving ? -4 : -22) * .005f * direction;
                art.ferry.transform.localPosition = new Vector3(xOffset, .02f, 0);
                art.ferryEcho.transform.localPosition = new Vector3(xOffset, -.02f, 0);
            }
            ShowFrame(art.ripple, rippleFrames, rippleAge, 7);
            ShowFrame(art.action, actionFrames, Time.time - actionStart, 10);
            ShowFrame(art.splash, splashFrames, Time.time - splashStart, 10);
            ShowFrame(art.bellRing, bellFrames, Time.time - bellStart, 7);
        }

        private float previousX;

        private static AudioClip CreateBell()
        {
            const int rate = 24000;
            var audio = new float[rate * 3];
            for (int i = 0; i < audio.Length; i++)
            {
                float t = (float)i / rate;
                audio[i] = Mathf.Min(1, t * 150) * (.24f * Mathf.Sin(1847 * t) * Mathf.Exp(-2.8f * t)
                    + .1f * Mathf.Sin(3695 * t) * Mathf.Exp(-4 * t) + .055f * Mathf.Sin(5146 * t) * Mathf.Exp(-6 * t));
            }
            var clip = AudioClip.Create("The Silent Bell", audio.Length, 1, rate, false);
            clip.SetData(audio, 0);
            return clip;
        }

        private RectTransform UiRect(Transform parent, string name, Rect rect)
        {
            var child = new GameObject(name, typeof(RectTransform));
            var layout = (RectTransform)child.transform;
            layout.SetParent(parent, false);
            layout.anchorMin = layout.anchorMax = new Vector2(.5f, .5f);
            layout.pivot = new Vector2(0, 1);
            layout.anchoredPosition = new Vector2(rect.x - 480, 255 - rect.y);
            layout.sizeDelta = rect.size;
            return layout;
        }

        private Text UiLabel(Transform parent, string name, Rect rect, string value, int size, bool gold = false)
        {
            var label = UiRect(parent, name, rect).gameObject.AddComponent<Text>();
            label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.fontSize = size;
            label.color = gold ? new Color(1, .86f, .61f) : new Color(.89f, .91f, .84f);
            label.fontStyle = gold ? FontStyle.Bold : FontStyle.Normal;
            label.text = value;
            label.alignment = TextAnchor.MiddleLeft;
            label.raycastTarget = false;
            return label;
        }

        private Button UiButton(Transform parent, string name, Rect rect, string text, out Text caption)
        {
            var frame = UiRect(parent, name, rect);
            var image = frame.gameObject.AddComponent<Image>();
            image.color = new Color(.18f, .34f, .35f);
            var button = frame.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            // Descendants share the canvas coordinate system by using the same logical center.
            caption = UiLabel(parent, name + " Caption", rect, text, 13);
            caption.alignment = TextAnchor.MiddleCenter;
            caption.rectTransform.SetParent(frame, true);
            caption.rectTransform.anchorMin = Vector2.zero;
            caption.rectTransform.anchorMax = Vector2.one;
            caption.rectTransform.offsetMin = caption.rectTransform.offsetMax = Vector2.zero;
            return button;
        }

        private RectTransform UiPanel(Transform parent, string name, Rect rect)
        {
            var layout = UiRect(parent, name, rect);
            var image = layout.gameObject.AddComponent<Image>();
            image.color = new Color(.055f, .095f, .115f, .94f);
            image.raycastTarget = false;
            return layout;
        }

        private void BuildHud()
        {
            var ui = new GameObject("HUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            ui.transform.SetParent(sceneObjects, false);
            var canvas = ui.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = ui.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(960, 510);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            UiPanel(ui.transform, "Header Backplate", new Rect(0, 0, 960, 56));
            UiLabel(ui.transform, "Game Title", new Rect(13, 2, 390, 30), "Reflection Lake", 23, true);
            chapterText = UiLabel(ui.transform, "Crossing Title", new Rect(15, 30, 580, 23), "CROSSING 1 / 4  ·  The hollow stone", 12);
            chapterButtons = new Button[Crossings.Length];
            for (int i = 0; i < chapterButtons.Length; i++)
                chapterButtons[i] = UiButton(ui.transform, "Crossing " + (i + 1), new Rect(754 + i * 46, 13, 39, 28), (i + 1).ToString(), out _);
            sideText = UiLabel(ui.transform, "Active World", new Rect(12, 60, 200, 24), "SURFACE  ↓", 12);
            UiPanel(ui.transform, "Footer Backplate", new Rect(0, 449, 960, 61));
            statusText = UiLabel(ui.transform, "Status and Hint", new Rect(13, 451, 770, 29), "Collect the lake lights and find the lantern arch.", 15);
            UiLabel(ui.transform, "Controls", new Rect(13, 482, 640, 22), "A / D or ← / →  Move    ·    W / ↑  Jump    ·    Space  Dive / Surface", 12);
            counterText = UiLabel(ui.transform, "Lake Light Count", new Rect(653, 480, 142, 23), "Lake lights  0 / 1", 12);
            hintButton = UiButton(ui.transform, "Hint Button", new Rect(798, 479, 66, 23), "Hint", out _);
            restartButton = UiButton(ui.transform, "Restart Button", new Rect(871, 479, 76, 23), "Restart", out _);

            endingPanel = UiPanel(ui.transform, "Crossing Complete", new Rect(306, 178, 348, 144)).gameObject;
            endingText = UiLabel(ui.transform, "Completion Title", new Rect(327, 192, 310, 38), "A light carried home.", 23, true);
            nextButton = UiButton(ui.transform, "Next Crossing Button", new Rect(330, 257, 298, 37), "Next crossing", out nextText);
            var panel = (RectTransform)endingPanel.transform;
            MoveIntoPanel(endingText.rectTransform, panel, new Vector2(21, -14));
            MoveIntoPanel((RectTransform)nextButton.transform, panel, new Vector2(24, -79));
            endingPanel.SetActive(false);

            var events = Group("Event System", sceneObjects, Vector3.zero).gameObject;
            events.AddComponent<EventSystem>();
            events.AddComponent<InputSystemUIInputModule>();
        }

        private static void MoveIntoPanel(RectTransform item, RectTransform panel, Vector2 offset)
        {
            item.SetParent(panel, false);
            item.anchorMin = item.anchorMax = new Vector2(0, 1);
            item.anchoredPosition = offset;
        }

        private void RefreshHud()
        {
            var state = (chapter, world, gathered, ferry, showHint, complete, status);
            if (lastHud.HasValue && lastHud.Value == state) return;
            lastHud = state;
            if (chapterText != null) chapterText.text = $"CROSSING {chapter + 1} / 4   ·   {Current.Name}";
            if (sideText != null) sideText.text = world == 0 ? "SURFACE  ↓" : "REFLECTION  ↑";
            if (statusText != null) statusText.text = showHint && !complete ? Current.Hint : status;
            if (counterText != null) counterText.text = HasFerry ? ferry.ToString() : $"Lake lights  {gathered} / {Current.Lights.Length}";
            if (endingPanel != null) endingPanel.SetActive(complete);
            if (!complete) return;
            if (endingText != null) endingText.text = status;
            if (nextText != null) nextText.text = HasFerry ? "Return to the first shore" : "Next crossing";
        }
        private void OnDestroy()
        {
            foreach (var material in materials.Values) ReleaseTransientObject(material);
            foreach (var sprite in backdropSprites) ReleaseTransientObject(sprite);
            ReleaseTransientObject(lake);
            ReleaseTransientObject(bellSound);
            foreach (var material in backdropMaterials) ReleaseTransientObject(material);
            foreach (var texture in backdropTextures)
            {
                texture.Release();
                ReleaseTransientObject(texture);
            }
        }

        private void ReleaseTransientObject(Object item)
        {
            if (item == null) return;
#if UNITY_EDITOR
            if (EditorUtility.IsPersistent(item)) return;
#endif
            if (Application.IsPlaying(gameObject)) Destroy(item);
            else DestroyImmediate(item);
        }
    }
}
