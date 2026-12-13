using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using Random = UnityEngine.Random;

namespace MoreDreams
{
    [BepInPlugin(Guid, "More Dreams", Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "DogEggz.MoreDreams";
        public const string Version = "1.0.0";
        const int UiLayer = 5;

        static readonly AccessTools.FieldRef<SleepUI, ParticleSystem> SleepFish = AccessTools.FieldRefAccess<SleepUI, ParticleSystem>("particles2");

        internal static Plugin Instance;
        internal static ParticleSystem fish;
        internal static ParticleSystemRenderer fishRenderer;
        internal static Transform view;
        internal static ConfigEntry<bool> alwaysMix;
        internal static ConfigEntry<bool> alwaysSingle;
        internal static ConfigEntry<bool>[] categoryOn;

        readonly ParticleSystem.Particle[] particles = new ParticleSystem.Particle[128];
        internal DreamObject[] shown;
        internal int fixedItem = -1;
        internal bool drawing;
        bool emissionWasOn;

        void Awake()
        {
            Instance = this;
            alwaysMix = Config.Bind("Dream", "Always show mix", false, "Every dream shows a mix of items from one category. Turns off Always show single type.");
            alwaysSingle = Config.Bind("Dream", "Always show single type", false, "Every dream shows only one item type. Turns off Always show mix.");
            alwaysMix.SettingChanged += (sender, args) => { if (alwaysMix.Value) alwaysSingle.Value = false; };
            alwaysSingle.SettingChanged += (sender, args) => { if (alwaysSingle.Value) alwaysMix.Value = false; };
            string[] names = DreamCatalog.GroupNames;
            categoryOn = new ConfigEntry<bool>[names.Length];
            for (int c = 0; c < names.Length; c++)
                categoryOn[c] = Config.Bind("Categories", names[c], true, "Show " + names[c].ToLowerInvariant() + " in dreams.");
            Harmony.CreateAndPatchAll(typeof(Hooks), Guid);
        }

        void LateUpdate()
        {
            if (!drawing && !GameState.sleeping)
            {
                if (emissionWasOn) emissionWasOn = false;
                return;
            }
            if (fish == null || view == null) return;
            bool on = fish.emission.enabled;
            if (on && !emissionWasOn) Pick();
            emissionWasOn = on;
            if (!drawing) return;
            int count = fish.GetParticles(particles);
            if (count == 0)
            {
                if (!on) drawing = false;
                return;
            }
            Transform system = fish.transform;
            Matrix4x4 place = Matrix4x4.TRS(system.position, system.rotation, system.localScale);
            Quaternion facing = view.rotation;
            float scale = system.localScale.x;
            DreamObject[] objects = shown;
            int kinds = objects.Length;
            for (int i = 0; i < count; i++)
            {
                DreamObject dream = objects[fixedItem >= 0 ? fixedItem : (int)(particles[i].randomSeed % (uint)kinds)];
                Matrix4x4 m = ParticleMatrix(ref particles[i], place, facing, scale, dream.tumble);
                DreamPart[] parts = dream.parts;
                for (int k = 0; k < parts.Length; k++)
                    Graphics.DrawMesh(parts[k].mesh, m * parts[k].matrix, parts[k].material, UiLayer, null, parts[k].submesh, null, ShadowCastingMode.Off, false, null, LightProbeUsage.Off, null);
            }
        }

        internal static Matrix4x4 ParticleMatrix(ref ParticleSystem.Particle particle, Matrix4x4 place, Quaternion facing, float scale, bool tumble)
        {
            float size = particle.GetCurrentSize(fish) * scale;
            Quaternion turn = facing * Quaternion.Euler(0f, 0f, -particle.rotation);
            if (tumble)
            {
                float axis = (particle.randomSeed % 360u) * Mathf.Deg2Rad;
                turn *= Quaternion.AngleAxis(particle.rotation, new Vector3(Mathf.Cos(axis), Mathf.Sin(axis), 0f));
            }
            return Matrix4x4.TRS(place.MultiplyPoint3x4(particle.position), turn, new Vector3(size, size, size));
        }

        internal void Pick()
        {
            DreamObject[][] groups = DreamCatalog.Groups;
            if (groups.Length == 0) return;
            bool mix = alwaysMix.Value;
            bool single = !mix && alwaysSingle.Value;
            int on = 0;
            int choices = 0;
            for (int c = 0; c < groups.Length; c++)
            {
                if (groups[c].Length == 0 || !categoryOn[c].Value) continue;
                on++;
                choices += (single ? 0 : 1) + (mix ? 0 : groups[c].Length);
            }
            if (on == 0)
            {
                drawing = false;
                if (fishRenderer != null && fishRenderer.enabled) fishRenderer.enabled = false;
                return;
            }
            DreamObject[] group;
            int item;
            do
            {
                int n = Random.Range(0, on);
                int pick = -1;
                do
                {
                    pick++;
                    if (groups[pick].Length > 0 && categoryOn[pick].Value) n--;
                }
                while (n >= 0);
                group = groups[pick];
                item = single || (!mix && Random.value < 2f / 3f) ? Random.Range(0, group.Length) : -1;
            }
            while (choices > 1 && group == shown && item == fixedItem);
            Show(group, item);
        }

        internal void Show(DreamObject[] group, int item)
        {
            shown = group;
            fixedItem = item;
            if (fishRenderer != null && fishRenderer.enabled) fishRenderer.enabled = false;
            drawing = true;
        }

        internal static void Keep(SleepUI sleepUI)
        {
            fish = SleepFish(sleepUI);
            fishRenderer = fish != null ? fish.GetComponent<ParticleSystemRenderer>() : null;
            Transform uiCamera = sleepUI.transform.root.Find("UI camera");
            Camera main = Camera.main;
            view = uiCamera != null ? uiCamera : (main != null ? main.transform : null);
            Instance.Logger.LogInfo("Sleep UI found: fish " + (fish != null) + ", view " + (view != null ? view.name : "none"));
        }

        static Material DreamMaterial()
        {
            if (fishRenderer == null)
            {
                SleepUI sleepUI = FindObjectOfType<SleepUI>();
                if (sleepUI != null) Keep(sleepUI);
            }
            return fishRenderer != null ? fishRenderer.sharedMaterial : null;
        }

        static class Hooks
        {
            [HarmonyPatch(typeof(PrefabsDirectory), "Start"), HarmonyPostfix]
            static void BuildCatalog(PrefabsDirectory __instance)
            {
                Instance.Logger.LogInfo("Dream catalog: " + DreamCatalog.Build(__instance, DreamMaterial()));
            }

            [HarmonyPatch(typeof(SleepUI), "Start"), HarmonyPostfix]
            static void KeepSleepUI(SleepUI __instance)
            {
                Keep(__instance);
            }
        }
    }

    internal struct DreamPart
    {
        public Mesh mesh;
        public int submesh;
        public Material material;
        public Matrix4x4 matrix;
    }

    internal sealed class DreamObject
    {
        public int prefab;
        public DreamPart[] parts;
        public bool tumble;
    }

    internal static class DreamCatalog
    {
        internal const float Length = 0.6f;
        const float Glow = 0.62f;

        internal static readonly int[][] GroupItems =
        {
            new[] { 31, 32, 33, 35, 36, 37, 38, 46, 34, 140, 141, 142, 148 },
            new[] { 43, 50, 155, 143, 51 },
            new[] { 42, 44, 49, 147, 149 },
            new[] { 48, 144, 145, 146, 150, 151, 152, 153 },
            new[] { 52, 53 },
            new[] { 59, 57, 373, 387, 388, 389 },
            new[] { 39, 41, 54 },
            new[] { 300, 301, 302, 311, 313, 315, 317, 319 },
            new[] { 80, 81, 82, 83, 84, 85, 86, 90 },
            new[] { 137, 138 },
        };

        internal static readonly string[] GroupNames = { "Fish", "Bread", "Fruit", "Mushrooms and vegetables", "Cheese", "Drinks", "Meat", "Pipes and tobacco", "Navigation tools", "Ship models" };

        static readonly int[] LabelledBoxes = { 373, 387, 388, 389, 311, 313, 315, 317, 319 };
        static readonly int[] Tumbling = { 53, 145 };
        static readonly Vector3[] Axes = { Vector3.right, Vector3.up, Vector3.forward };
        static readonly string[] BlendFloats = { "_Mode", "_SrcBlend", "_DstBlend", "_ZWrite", "_Cutoff" };
        static readonly string[] SourceKeywords = { "_ALPHATEST_ON", "_ALPHABLEND_ON", "_ALPHAPREMULTIPLY_ON", "_SPECULARHIGHLIGHTS_OFF", "_GLOSSYREFLECTIONS_OFF" };

        internal static DreamObject[][] Groups = new DreamObject[0][];

        static readonly Dictionary<Material, Material> glowCopies = new Dictionary<Material, Material>();
        static Shader standard;
        static Material dreamBase;

        internal static string Build(PrefabsDirectory directory, Material dreamMaterial)
        {
            standard = Shader.Find("Standard");
            dreamBase = dreamMaterial;
            if (standard == null || directory == null || directory.directory == null)
            {
                Groups = new DreamObject[0][];
                return "no Standard shader or prefab directory: the vanilla dream stays";
            }
            var groups = new List<DreamObject[]>();
            var objects = new List<DreamObject>();
            int count = 0;
            int boxes = 0;
            foreach (int[] items in GroupItems)
            {
                objects.Clear();
                foreach (int index in items)
                {
                    if (index >= directory.directory.Length || directory.directory[index] == null) continue;
                    DreamObject dream = Template(index, directory.directory[index].transform);
                    if (dream == null) continue;
                    dream.tumble = Array.IndexOf(Tumbling, index) >= 0;
                    if (Array.IndexOf(LabelledBoxes, index) >= 0)
                    {
                        if (dream.parts.Length < 2) continue;
                        boxes++;
                    }
                    objects.Add(dream);
                }
                groups.Add(objects.ToArray());
                count += objects.Count;
            }
            glowCopies.Clear();
            Groups = groups.ToArray();
            return Groups.Length + " groups, " + count + " objects, " + boxes + " labelled boxes, vanilla dream material " + (dreamMaterial != null ? dreamMaterial.name : "not found");
        }

        static DreamObject Template(int index, Transform root)
        {
            var parts = new List<DreamPart>();
            bool first = true;
            Bounds bounds = default;
            foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!renderer.enabled || !ActiveUnder(renderer.transform, root)) continue;
                MeshFilter filter = renderer.GetComponent<MeshFilter>();
                Mesh mesh = filter != null ? filter.sharedMesh : null;
                if (mesh == null) continue;
                Matrix4x4 local = LocalTo(renderer.transform, root);
                Material[] materials = renderer.sharedMaterials;
                bool used = false;
                for (int sub = 0; sub < mesh.subMeshCount; sub++)
                {
                    Material material = sub < materials.Length ? materials[sub] : null;
                    if (material == null || material.shader == null) continue;
                    if (material.name.StartsWith("item empty outline material", StringComparison.Ordinal) || material.shader.name == "GUI/Text Shader") continue;
                    parts.Add(new DreamPart { mesh = mesh, submesh = sub, material = GlowCopy(material), matrix = local });
                    used = true;
                }
                if (!used) continue;
                Vector3 c = mesh.bounds.center;
                Vector3 e = mesh.bounds.extents;
                for (int k = 0; k < 8; k++)
                {
                    Vector3 corner = local.MultiplyPoint3x4(c + new Vector3((k & 1) == 0 ? -e.x : e.x, (k & 2) == 0 ? -e.y : e.y, (k & 4) == 0 ? -e.z : e.z));
                    if (first)
                    {
                        bounds = new Bounds(corner, Vector3.zero);
                        first = false;
                    }
                    else bounds.Encapsulate(corner);
                }
            }
            if (parts.Count == 0) return null;
            Matrix4x4 turn = Turn(bounds);
            DreamPart[] array = parts.ToArray();
            for (int i = 0; i < array.Length; i++) array[i].matrix = turn * array[i].matrix;
            return new DreamObject { prefab = index, parts = array };
        }

        static Matrix4x4 Turn(Bounds bounds)
        {
            Vector3 size = bounds.size;
            float[] lengths = { size.x, size.y, size.z };
            int[] order = { 0, 1, 2 };
            Array.Sort(lengths, order);
            Quaternion facing = Quaternion.Euler(0f, 180f, 0f) * Quaternion.Inverse(Quaternion.LookRotation(Axes[order[0]], Axes[order[1]]));
            float longest = Mathf.Max(lengths[2], 0.0001f);
            return Matrix4x4.Scale(Vector3.one * (Length / longest)) * Matrix4x4.Rotate(facing) * Matrix4x4.Translate(-bounds.center);
        }

        static Matrix4x4 LocalTo(Transform t, Transform root)
        {
            Matrix4x4 m = Matrix4x4.identity;
            while (t != null && t != root)
            {
                m = Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale) * m;
                t = t.parent;
            }
            return m;
        }

        static bool ActiveUnder(Transform t, Transform root)
        {
            while (t != null && t != root)
            {
                if (!t.gameObject.activeSelf) return false;
                t = t.parent;
            }
            return true;
        }

        static Material GlowCopy(Material source)
        {
            if (glowCopies.TryGetValue(source, out Material copy)) return copy;
            copy = dreamBase != null ? new Material(dreamBase) : new Material(standard);
            copy.name = source.name + " (dream)";
            copy.SetColor("_Color", Color.black);
            bool hasTexture = source.HasProperty("_MainTex");
            Texture texture = hasTexture ? source.GetTexture("_MainTex") : null;
            Color tint = source.HasProperty("_Color") ? source.GetColor("_Color") : Color.white;
            bool ownGlow = source.IsKeywordEnabled("_EMISSION") && source.HasProperty("_EmissionColor") && source.GetColor("_EmissionColor").maxColorComponent > 0f;
            copy.EnableKeyword("_EMISSION");
            copy.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            copy.SetTexture("_MainTex", texture);
            copy.SetTexture("_EmissionMap", ownGlow && source.HasProperty("_EmissionMap") ? source.GetTexture("_EmissionMap") : texture);
            copy.SetColor("_EmissionColor", (ownGlow ? source.GetColor("_EmissionColor") : tint) * Glow);
            copy.mainTextureScale = hasTexture ? source.mainTextureScale : Vector2.one;
            copy.mainTextureOffset = hasTexture ? source.mainTextureOffset : Vector2.zero;
            string renderType = source.GetTag("RenderType", false);
            bool seeThrough = texture != null && (renderType == "Transparent" || renderType == "TransparentCutout");
            if (seeThrough || (source.renderQueue > 2000 && source.renderQueue < 2450)) copy.renderQueue = source.renderQueue;
            if (seeThrough)
            {
                copy.SetOverrideTag("RenderType", renderType);
                foreach (string name in BlendFloats)
                    if (source.HasProperty(name)) copy.SetFloat(name, source.GetFloat(name));
                foreach (string keyword in SourceKeywords)
                    if (source.IsKeywordEnabled(keyword)) copy.EnableKeyword(keyword);
            }
            glowCopies[source] = copy;
            return copy;
        }
    }
}
