#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// L9 Quest Material Converter v2: Renderer + VRCFury Material Swap
// Unity 2022.3 / VRChat SDK3. No requiere referenciar APIs de VRCQuestTools.
// Modifica SOLO las referencias a materiales del avatar seleccionado en la escena.
// Crea nuevos .mat en Assets; NO modifica los .mat originales ni los FBX.
public class L9QuestMaterialConverter : EditorWindow
{
    private enum NormalShader { ToonStandard, StandardLite, ToonLit, Diffuse }
    private enum ParticleShader { Automatico, Additive, Multiply }

    private sealed class MaterialUse
    {
        public Renderer renderer;
        public int slot; // -1 = ParticleSystemRenderer.trailMaterial
        public Material material;
        public bool particle;
        public string shader;
        public bool needsConversion;
        public string targetShader;
    }

    // Los Material Swap de VRCFury NO estan en Renderer.sharedMaterials.
    // Son referencias serializadas dentro de los componentes VRCFury; por eso
    // la version anterior no las veia ni las convertia.
    private sealed class FuryMaterialUse
    {
        public Component component;
        public string propertyPath;
        public Material material;
        public string shader;
        public string targetShader;
        public bool needsConversion;
        public bool particle;
    }

    private readonly List<FuryMaterialUse> furyEntries = new List<FuryMaterialUse>();
    private int furyComponentsFound;
    private int furyMaterialsFound;

    private GameObject avatar;
    private NormalShader normalShader = NormalShader.ToonStandard;
    private ParticleShader particleShader = ParticleShader.Automatico;
    private bool detectParticleShadersOnMeshes = true;
    private bool optimizeParticles = false;
    private int maxParticles = 60;
    private bool showDetails = true;
    private Vector2 scroll;
    private readonly List<MaterialUse> entries = new List<MaterialUse>();
    private readonly List<string> animationWarnings = new List<string>();
    private string scanStatus = "";
    private bool hasScan = false;

    [MenuItem("Tools/L9/Quest/Corregir materiales y particulas")]
    private static void Open()
    {
        var window = GetWindow<L9QuestMaterialConverter>("L9 Quest Materials");
        window.minSize = new Vector2(590, 500);
        window.Show();
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("L9 | CORRECTOR DE MATERIALES QUEST", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "Arrastra aqui el AVATAR YA CONVERTIDO A QUEST desde Hierarchy. " +
            "Se crean materiales NUEVOS para VRChat/Mobile y se asignan a sus Renderers, " +
            "incluidos los desactivados, Particle Systems, Trails, Lines y referencias de " +
            "VRCFury (Material Swap en Toggles). No cambia los materiales originales de PC.", MessageType.Info);

        EditorGUI.BeginChangeCheck();
        avatar = (GameObject)EditorGUILayout.ObjectField("Avatar Quest (Hierarchy)", avatar, typeof(GameObject), true);
        normalShader = (NormalShader)EditorGUILayout.EnumPopup("Shader para mallas", normalShader);
        particleShader = (ParticleShader)EditorGUILayout.EnumPopup("Shader para particulas", particleShader);
        detectParticleShadersOnMeshes = EditorGUILayout.ToggleLeft(
            "Reconocer shaders de particulas tambien en MeshRenderer/SkinnedMeshRenderer", detectParticleShadersOnMeshes);
        optimizeParticles = EditorGUILayout.ToggleLeft("Opcional: limitar maxParticles por sistema", optimizeParticles);
        if (optimizeParticles) maxParticles = EditorGUILayout.IntSlider("Limite por Particle System", maxParticles, 10, 500);
        if (EditorGUI.EndChangeCheck()) hasScan = false;

        if (avatar == null)
        {
            EditorGUILayout.HelpBox("Selecciona un avatar de la jerarquia para comenzar.", MessageType.Warning);
            return;
        }
        if (EditorUtility.IsPersistent(avatar) || !avatar.scene.IsValid())
        {
            EditorGUILayout.HelpBox("Debes arrastrar el avatar de HIERARCHY, no un prefab desde Project.", MessageType.Error);
            return;
        }
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
            EditorGUILayout.HelpBox("La plataforma activa no es Android. Puedes preparar los .mat, pero comprueba Build Target = Android antes de subir a Quest.", MessageType.Warning);

        EditorGUILayout.Space();
        if (GUILayout.Button("1. ANALIZAR AVATAR (INCLUIDOS OBJETOS DESACTIVADOS)", GUILayout.Height(34))) Scan();
        if (!hasScan) return;

        int need = entries.Count(e => e.needsConversion) + furyEntries.Count(e => e.needsConversion);
        int total = entries.Count + furyEntries.Count;
        int particle = entries.Count(e => e.particle && e.needsConversion) + furyEntries.Count(e => e.particle && e.needsConversion);
        EditorGUILayout.LabelField("Referencias totales: " + total + " | Para convertir: " + need + " | Particulas: " + particle, EditorStyles.boldLabel);
        EditorGUILayout.LabelField("VRCFury: " + furyComponentsFound + " componentes | " + furyMaterialsFound +
            " referencias Material | " + furyEntries.Count(e => e.needsConversion) + " pendientes", EditorStyles.boldLabel);
        EditorGUILayout.LabelField("Advertencias de animaciones con cambios de material: " + animationWarnings.Count);
        if (!string.IsNullOrEmpty(scanStatus)) EditorGUILayout.HelpBox(scanStatus, MessageType.Info);

        showDetails = EditorGUILayout.Foldout(showDetails, "Vista previa de materiales a sustituir", true);
        if (showDetails)
        {
            scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.MinHeight(120), GUILayout.MaxHeight(225));
            int shown = 0;
            foreach (var item in entries)
            {
                if (!item.needsConversion || shown >= 250) continue;
                string display = "MALLA " + GetPath(item.renderer.transform, avatar.transform) +
                    (item.slot < 0 ? " [TrailMaterial]" : " [slot " + item.slot + "]") +
                    " | " + item.material.name + " | " + item.shader + " -> " + item.targetShader;
                EditorGUILayout.SelectableLabel(display, EditorStyles.miniLabel, GUILayout.Height(19));
                shown++;
            }
            foreach (var item in furyEntries)
            {
                if (!item.needsConversion || shown >= 250) continue;
                string display = "VRCFURY " + GetPath(item.component.transform, avatar.transform) +
                    " [" + item.propertyPath + "] | " + item.material.name +
                    " | " + item.shader + " -> " + item.targetShader;
                EditorGUILayout.SelectableLabel(display, EditorStyles.miniLabel, GUILayout.Height(19));
                shown++;
            }
            if (need > 250) EditorGUILayout.LabelField("... y " + (need - 250) + " mas.");
            EditorGUILayout.EndScrollView();
        }

        if (animationWarnings.Count > 0)
            EditorGUILayout.HelpBox("IMPORTANTE: hay clips que cambian materiales mediante animaciones. Esta version NO edita controladores ni clips .anim; si un efecto vuelve a verse PC al activarlo, revisa las referencias indicadas en el informe.", MessageType.Warning);

        GUI.enabled = need > 0 || (optimizeParticles && avatar.GetComponentsInChildren<ParticleSystem>(true).Length > 0);
        if (GUILayout.Button("2. CREAR COPIAS QUEST Y ASIGNAR AL AVATAR", GUILayout.Height(44))) Convert();
        GUI.enabled = true;
        EditorGUILayout.HelpBox("Ctrl+Z revierte las asignaciones, pero no elimina los .mat nuevos. " +
            "Los materiales Quest se crean en Assets/L9_Quest_Materials. Guarda la escena con Ctrl+S. " +
            "Los Material Swap de VRCFury se editan en la copia del avatar seleccionada.", MessageType.None);
    }

    private void Scan()
    {
        hasScan = true;
        entries.Clear();
        furyEntries.Clear();
        furyComponentsFound = 0;
        furyMaterialsFound = 0;
        animationWarnings.Clear();
        if (avatar == null) return;
        Renderer[] renderers = avatar.GetComponentsInChildren<Renderer>(true);
        int missing = 0;
        foreach (Renderer renderer in renderers)
        {
            if (renderer == null) continue;
            var mats = renderer.sharedMaterials;
            bool isParticleRenderer = renderer is ParticleSystemRenderer || renderer is TrailRenderer || renderer is LineRenderer;
            for (int slot = 0; slot < mats.Length; slot++)
            {
                if (mats[slot] == null) { missing++; continue; }
                AddUse(renderer, slot, mats[slot], isParticleRenderer);
            }
            var psRenderer = renderer as ParticleSystemRenderer;
            if (psRenderer != null && psRenderer.trailMaterial != null)
                AddUse(renderer, -1, psRenderer.trailMaterial, true);
        }
        ScanVRCFuryMaterials();
        ScanAnimationMaterials();
        int uniqueMaterials = entries.Select(x => x.material)
            .Concat(furyEntries.Select(x => x.material)).Distinct().Count();
        scanStatus = "Detectados " + renderers.Length + " Renderers, " + furyComponentsFound +
                     " componentes VRCFury y " + uniqueMaterials +
                     " materiales distintos. Materiales vacios: " + missing + ".";
        Repaint();
    }

    private void AddUse(Renderer renderer, int slot, Material mat, bool particleRenderer)
    {
        string name = mat.shader != null ? mat.shader.name : "<sin shader>";
        bool particle = particleRenderer ||
            (detectParticleShadersOnMeshes && name.IndexOf("Particle", StringComparison.OrdinalIgnoreCase) >= 0);
        string target = particle ? GetParticleTarget(mat) : GetNormalTarget();
        bool allowed = IsMobileAvatarShader(name);
        bool properParticle = name == "VRChat/Mobile/Particles/Additive" || name == "VRChat/Mobile/Particles/Multiply";
        // Mantener los materiales Quest validos; los efectos de particulas con shaders de malla se corrigen.
        bool shouldConvert = !allowed || (particleRenderer && !properParticle);
        entries.Add(new MaterialUse {
            renderer = renderer, slot = slot, material = mat, particle = particle,
            shader = name, needsConversion = shouldConvert, targetShader = target
        });
    }

    // Inspecciona TODAS las referencias Material contenidas en los componentes VRCFury.
    // Incluye Material Swap de toggles, gestures, acciones anidadas y serializacion
    // SerializeReference (VRCFury v3); no depende de APIs internas ni nombres de campos.
    // NO toca assets compartidos: el cambio se aplica en el componente de la jerarquia.
    private void ScanVRCFuryMaterials()
    {
        foreach (Component component in avatar.GetComponentsInChildren<Component>(true))
        {
            if (component == null || !IsVRCFuryComponent(component)) continue;
            furyComponentsFound++;
            try
            {
                var serialized = new SerializedObject(component);
                serialized.Update();
                SerializedProperty iterator = serialized.GetIterator();
                int safety = 0;
                bool enterChildren = true;
                while (iterator.Next(enterChildren))
                {
                    enterChildren = true;
                    if (++safety > 100000)
                    {
                        animationWarnings.Add("VRCFury: inspeccion interrumpida por limite de seguridad: " + component.name);
                        break;
                    }
                    if (iterator.propertyType != SerializedPropertyType.ObjectReference) continue;
                    Material material = iterator.objectReferenceValue as Material;
                    if (material == null) continue;
                    furyMaterialsFound++;
                    string shaderName = material.shader == null ? "<sin shader>" : material.shader.name;
                    bool particle = MaterialLooksLikeParticle(material) || MaterialUsedByParticleRenderer(material);
                    string target = particle ? GetParticleTarget(material) : GetNormalTarget();
                    bool allowed = IsMobileAvatarShader(shaderName);
                    bool properParticle = shaderName == "VRChat/Mobile/Particles/Additive" ||
                                          shaderName == "VRChat/Mobile/Particles/Multiply";
                    furyEntries.Add(new FuryMaterialUse
                    {
                        component = component,
                        propertyPath = iterator.propertyPath,
                        material = material,
                        shader = shaderName,
                        particle = particle,
                        targetShader = target,
                        needsConversion = !allowed || (particle && !properParticle)
                    });
                }
            }
            catch (Exception ex)
            {
                animationWarnings.Add("VRCFury en " + GetPath(component.transform, avatar.transform) +
                    ": no se pudo inspeccionar: " + ex.Message);
            }
        }
    }

    private static bool IsVRCFuryComponent(Component c)
    {
        Type type = c.GetType();
        // En las versiones actuales el componente principal es VF.Model.VRCFury.
        // Se admite otro namespace/nombre de VRCFury para versiones anteriores.
        string full = type.FullName ?? "";
        return full == "VF.Model.VRCFury" ||
               full.StartsWith("VF.Component.", StringComparison.Ordinal) ||
               full.StartsWith("VRCFury.", StringComparison.Ordinal) ||
               type.Name.IndexOf("VRCFury", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool MaterialLooksLikeParticle(Material mat)
    {
        string shaderName = mat.shader != null ? mat.shader.name : "";
        return shaderName.IndexOf("particle", StringComparison.OrdinalIgnoreCase) >= 0 ||
               mat.name.IndexOf("particle", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private bool MaterialUsedByParticleRenderer(Material mat)
    {
        return entries.Any(e => e.material == mat && e.particle);
    }

    private string GetNormalTarget()
    {
        switch (normalShader)
        {
            case NormalShader.StandardLite: return "VRChat/Mobile/Standard Lite";
            case NormalShader.ToonLit: return "VRChat/Mobile/Toon Lit";
            case NormalShader.Diffuse: return "VRChat/Mobile/Diffuse";
            default: return "VRChat/Mobile/Toon Standard";
        }
    }

    private string GetParticleTarget(Material source)
    {
        if (particleShader == ParticleShader.Additive) return "VRChat/Mobile/Particles/Additive";
        if (particleShader == ParticleShader.Multiply) return "VRChat/Mobile/Particles/Multiply";
        string shaderName = source.shader == null ? "" : source.shader.name;
        string name = (source.name + " " + shaderName).ToLowerInvariant();
        if (name.Contains("multiply") || name.Contains("darken") || name.Contains("mult_"))
            return "VRChat/Mobile/Particles/Multiply";
        try
        {
            if (source.HasProperty("_SrcBlend") && source.HasProperty("_DstBlend"))
            {
                int src = source.GetInt("_SrcBlend");
                int dst = source.GetInt("_DstBlend");
                if ((src == (int)BlendMode.DstColor && dst == (int)BlendMode.Zero) ||
                    (src == (int)BlendMode.Zero && dst == (int)BlendMode.SrcColor))
                    return "VRChat/Mobile/Particles/Multiply";
            }
        }
        catch { /* parametros de shader no estandar */ }
        return "VRChat/Mobile/Particles/Additive";
    }

    private static bool IsMobileAvatarShader(string shader)
    {
        switch (shader)
        {
            case "VRChat/Mobile/Toon Standard":
            case "VRChat/Mobile/Standard Lite":
            case "VRChat/Mobile/Bumped Diffuse":
            case "VRChat/Mobile/Bumped Mapped Specular":
            case "VRChat/Mobile/Diffuse":
            case "VRChat/Mobile/MatCap Lit":
            case "VRChat/Mobile/Toon Lit":
            case "VRChat/Mobile/Particles/Additive":
            case "VRChat/Mobile/Particles/Multiply":
                return true;
            default: return false;
        }
    }

    private void ScanAnimationMaterials()
    {
        var controllers = new HashSet<RuntimeAnimatorController>();
        foreach (var animator in avatar.GetComponentsInChildren<Animator>(true))
            if (animator.runtimeAnimatorController != null) controllers.Add(animator.runtimeAnimatorController);

        // Localiza el FX y las demas capas del VRC Avatar Descriptor mediante SerializedObject.
        // No requiere importar namespaces del SDK de VRChat; compatible con distintos SDK3.
        foreach (Component component in avatar.GetComponentsInChildren<Component>(true))
        {
            if (component == null || component.GetType().Name != "VRCAvatarDescriptor") continue;
            try
            {
                var serialized = new SerializedObject(component);
                foreach (var propertyName in new[] { "baseAnimationLayers", "specialAnimationLayers" })
                {
                    var property = serialized.FindProperty(propertyName);
                    if (property == null || !property.isArray) continue;
                    for (int i = 0; i < property.arraySize; i++)
                    {
                        var controllerProperty = property.GetArrayElementAtIndex(i).FindPropertyRelative("animatorController");
                        var controller = controllerProperty != null ? controllerProperty.objectReferenceValue as RuntimeAnimatorController : null;
                        if (controller != null) controllers.Add(controller);
                    }
                }
            }
            catch (Exception ex) { animationWarnings.Add("No se pudo inspeccionar Descriptor: " + ex.Message); }
        }
        var processed = new HashSet<AnimationClip>();
        foreach (RuntimeAnimatorController controller in controllers)
        {
            if (controller == null) continue;
            try
            {
                foreach (var clip in controller.animationClips)
                    CheckClipMaterials(clip, processed, controller.name);
            }
            catch (Exception ex) { animationWarnings.Add("Controller " + controller.name + ": " + ex.Message); }
        }
        foreach (var animation in avatar.GetComponentsInChildren<Animation>(true))
            foreach (AnimationState state in animation)
                CheckClipMaterials(state.clip, processed, animation.name);
    }

    private void CheckClipMaterials(AnimationClip clip, HashSet<AnimationClip> processed, string owner)
    {
        if (clip == null || !processed.Add(clip)) return;
        try
        {
            foreach (var binding in AnimationUtility.GetObjectReferenceCurveBindings(clip))
            {
                var keyframes = AnimationUtility.GetObjectReferenceCurve(clip, binding);
                foreach (var key in keyframes)
                {
                    Material material = key.value as Material;
                    if (material == null) continue;
                    string shader = material.shader == null ? "<ninguno>" : material.shader.name;
                    if (IsMobileAvatarShader(shader)) continue;
                    string warning = "Clip: " + clip.name + " (" + owner + ") | " +
                                     binding.path + " :: " + binding.propertyName + " | material: " +
                                     material.name + " | shader: " + shader;
                    if (!animationWarnings.Contains(warning)) animationWarnings.Add(warning);
                }
            }
        }
        catch (Exception ex) { animationWarnings.Add("Clip " + clip.name + ": " + ex.Message); }
    }

    private void Convert()
    {
        if (avatar == null) return;
        Scan();
        int count = entries.Count(e => e.needsConversion) + furyEntries.Count(e => e.needsConversion);
        if (count == 0 && !optimizeParticles)
        {
            EditorUtility.DisplayDialog("L9 Quest", "No se han encontrado materiales para convertir.", "OK");
            return;
        }
        if (!EditorUtility.DisplayDialog("Convertir avatar Quest",
            "Se crearan copias de los materiales incompatibles y se asignaran SOLO al avatar seleccionado: " + avatar.name +
            ".\n\nMateriales por convertir (referencias): " + count +
            "\nEn VRCFury: " + furyEntries.Count(e => e.needsConversion) +
            "\n\nLos FBX, .mat originales y animaciones no se modificaran. Continuar?", "Convertir", "Cancelar")) return;

        string folder = CreateOutputFolder(avatar.name);
        var created = new Dictionary<string, Material>();
        var report = new StringBuilder();
        report.AppendLine("L9 QUEST MATERIAL CONVERTER | " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        report.AppendLine("Avatar: " + avatar.name);
        report.AppendLine("Carpeta de salida: " + folder);
        report.AppendLine("El script no modifica .anim, .controller, FBX ni los .mat originales.");
        report.AppendLine("Material Swap VRCFury se modifica SOLO en el avatar seleccionado.");
        report.AppendLine();
        int changed = 0, errors = 0, capped = 0, furyChanged = 0;
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("L9 Convertir materiales Quest");
        try
        {
            // Agrupar por Renderer para no perder cambios al escribir sharedMaterials repetidamente.
            foreach (var renderer in entries.Where(x => x.needsConversion).Select(x => x.renderer).Distinct())
            {
                if (renderer == null) continue;
                Undo.RecordObject(renderer, "L9 materiales Quest");
                var mats = renderer.sharedMaterials;
                bool modifiedSlots = false;
                foreach (var item in entries.Where(x => x.renderer == renderer && x.needsConversion))
                {
                    var converted = ConvertMaterial(item.material, item.targetShader, folder, created, report);
                    if (converted == null) { errors++; continue; }
                    if (item.slot == -1)
                    {
                        var psRenderer = renderer as ParticleSystemRenderer;
                        if (psRenderer != null) { psRenderer.trailMaterial = converted; changed++; }
                    }
                    else if (item.slot < mats.Length)
                    {
                        mats[item.slot] = converted;
                        changed++;
                        modifiedSlots = true;
                    }
                    report.AppendLine("ASIGNADO: " + GetPath(renderer.transform, avatar.transform) +
                        " | " + (item.slot == -1 ? "TrailMaterial" : "slot " + item.slot) +
                        " | " + item.material.name + " -> " + converted.name);
                }
                if (modifiedSlots) renderer.sharedMaterials = mats;
                EditorUtility.SetDirty(renderer);
            }
            // IMPORTANTE: VRCFury almacena los swaps en componentes, no en los Renderers.
            // Se vuelven a buscar las propiedades por su ruta serializada y se aplican
            // los cambios sobre el componente de la escena para no tocar el prefab fuente.
            foreach (Component component in furyEntries.Where(x => x.needsConversion)
                         .Select(x => x.component).Distinct())
            {
                if (component == null) continue;
                var serialized = new SerializedObject(component);
                serialized.Update();
                bool modified = false;
                foreach (var item in furyEntries.Where(x => x.component == component && x.needsConversion))
                {
                    SerializedProperty property = serialized.FindProperty(item.propertyPath);
                    if (property == null || property.propertyType != SerializedPropertyType.ObjectReference)
                    {
                        errors++;
                        report.AppendLine("ERROR VRCFURY: no se encontro " + item.propertyPath);
                        continue;
                    }
                    // No sobrescribir si alguien ha cambiado el campo desde el escaneo.
                    if (property.objectReferenceValue != item.material)
                    {
                        report.AppendLine("OMITIDO VRCFURY: referencia cambiada mientras se ejecutaba: " + item.propertyPath);
                        continue;
                    }
                    var converted = ConvertMaterial(item.material, item.targetShader,
                        folder, created, report);
                    if (converted == null) { errors++; continue; }
                    Undo.RecordObject(component, "L9 VRCFury Material Swap Quest");
                    property.objectReferenceValue = converted;
                    furyChanged++;
                    modified = true;
                    report.AppendLine("VRCFURY SWAP: " + GetPath(component.transform, avatar.transform) +
                        " | " + item.propertyPath + " | " + item.material.name +
                        " -> " + converted.name);
                }
                if (modified)
                {
                    serialized.ApplyModifiedProperties();
                    EditorUtility.SetDirty(component);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(component);
                }
            }
            if (optimizeParticles)
            {
                foreach (var ps in avatar.GetComponentsInChildren<ParticleSystem>(true))
                {
                    var main = ps.main;
                    if (main.maxParticles <= maxParticles) continue;
                    Undo.RecordObject(ps, "L9 limite de particulas Quest");
                    int old = main.maxParticles;
                    main.maxParticles = maxParticles;
                    capped++;
                    EditorUtility.SetDirty(ps);
                    report.AppendLine("LIMITE PARTICULAS: " + GetPath(ps.transform, avatar.transform) + " | " + old + " -> " + maxParticles);
                }
            }
        }
        catch (Exception ex)
        {
            errors++;
            report.AppendLine("ERROR GLOBAL: " + ex);
            Debug.LogException(ex);
        }
        finally
        {
            Undo.CollapseUndoOperations(group);
            report.AppendLine();
            report.AppendLine("RESUMEN: Renderer = " + changed + ", VRCFury Material Swap = " + furyChanged +
                              ", errores = " + errors + ", sistemas limitados = " + capped +
                              ", materiales nuevos = " + created.Count);
            report.AppendLine();
            report.AppendLine("ADVERTENCIAS: materiales asignados por clips de animacion");
            foreach (string warning in animationWarnings) report.AppendLine("- " + warning);
            report.AppendLine();
            report.AppendLine("LIMITACIONES:");
            report.AppendLine("- Los shader effects avanzados (Poiyomi, lilToon, aura, outline, transparencia) no tienen equivalencia exacta.");
            report.AppendLine("- Los clips que cambian materiales pueden restaurar materiales PC durante las animaciones.");
            report.AppendLine("- Las texturas usan los mismos assets originales; revisa import settings Android y memoria.");
            report.AppendLine("- Los Particle Systems estan sujetos a los limites de rendimiento de VRChat en Quest.");
            report.AppendLine("- VRCQuestTools/NDMF puede generar o reasignar materiales durante la compilacion.");
            string reportFile = folder + "/Informe_L9_Quest.txt";
            File.WriteAllText(ToAbsolutePath(reportFile), report.ToString(), Encoding.UTF8);
            AssetDatabase.Refresh();
            AssetDatabase.SaveAssets();
            Debug.Log("[L9 Quest] Conversion completada. Renderer=" + changed +
                      ", VRCFury=" + furyChanged + ", materiales nuevos=" + created.Count +
                      ", errores=" + errors + ". Informe: " + reportFile, avatar);
            Scan();
            EditorUtility.DisplayDialog("L9 Quest - Resultado",
                "Materiales en Renderer: " + changed + "\nMaterial Swap de VRCFury: " + furyChanged +
                "\nMateriales creados: " + created.Count +
                "\nErrores: " + errors + "\nParticle Systems limitados: " + capped +
                "\n\nInforme: " + reportFile + "\n\nComprueba las animaciones y la vista de Quest.", "Entendido");
        }
    }

    private static Material ConvertMaterial(Material src, string targetShaderName, string folder,
        Dictionary<string, Material> cache, StringBuilder log)
    {
        if (src == null) return null;
        string key = src.GetInstanceID() + "|" + targetShaderName;
        if (cache.TryGetValue(key, out var cached)) return cached;
        Shader shader = Shader.Find(targetShaderName);
        if (shader == null)
        {
            log.AppendLine("ERROR: no se encontro shader: " + targetShaderName + " para " + src.name);
            return null;
        }
        Material dest = new Material(shader);
        dest.name = Sanitize(src.name) + "_Quest";
        dest.enableInstancing = true;
        dest.doubleSidedGI = src.doubleSidedGI;
        dest.globalIlluminationFlags = src.globalIlluminationFlags;

        Texture texture = GetFirstTexture(src, "_MainTex", "_BaseMap", "_BaseColorMap", "_MainTexture", "_Tex", "_Texture", "_MainTex2");
        if (texture == null) texture = src.mainTexture;
        SetTexture(dest, "_MainTex", texture);
        SetTexture(dest, "_BaseMap", texture);
        CopyMainTextureUV(src, dest);

        Color color = GetFirstColor(src, "_Color", "_BaseColor", "_MainColor", "_TintColor", "_BaseColorFactor");
        SetColor(dest, "_Color", color);
        SetColor(dest, "_BaseColor", color);
        SetColor(dest, "_TintColor", color);

        // Copiar propiedades solamente cuando ambos shaders las reconocen.
        CopyTextureIfPossible(src, dest, "_BumpMap");
        CopyTextureIfPossible(src, dest, "_EmissionMap");
        CopyTextureIfPossible(src, dest, "_MetallicGlossMap");
        CopyFloatIfPossible(src, dest, "_BumpScale");
        CopyFloatIfPossible(src, dest, "_Metallic");
        CopyFloatIfPossible(src, dest, "_Glossiness");
        CopyColorIfPossible(src, dest, "_EmissionColor");

        string materialPath = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + dest.name + ".mat");
        AssetDatabase.CreateAsset(dest, materialPath);
        cache[key] = dest;
        string previous = src.shader != null ? src.shader.name : "<ninguno>";
        log.AppendLine("CREADO: " + materialPath + " | " + previous + " -> " + targetShaderName);
        if (src.renderQueue >= 3000 || previous.IndexOf("transparent", StringComparison.OrdinalIgnoreCase) >= 0)
            log.AppendLine("  AVISO: fuente con posible transparencia; el efecto no tiene equivalencia visual exacta en Quest.");
        if (previous.IndexOf("Poiyomi", StringComparison.OrdinalIgnoreCase) >= 0 ||
            previous.IndexOf("lilToon", StringComparison.OrdinalIgnoreCase) >= 0)
            log.AppendLine("  AVISO: shader complejo; solo se preservan las propiedades basicas compatibles.");
        return dest;
    }

    private static Texture GetFirstTexture(Material material, params string[] names)
    {
        foreach (string name in names)
            if (material.HasProperty(name) && material.GetTexture(name) != null)
                return material.GetTexture(name);
        return null;
    }
    private static Color GetFirstColor(Material material, params string[] names)
    {
        foreach (string name in names)
            if (material.HasProperty(name)) return material.GetColor(name);
        return Color.white;
    }
    private static void SetTexture(Material mat, string name, Texture texture)
    {
        if (texture != null && mat.HasProperty(name)) mat.SetTexture(name, texture);
    }
    private static void SetColor(Material mat, string name, Color color)
    {
        if (mat.HasProperty(name)) mat.SetColor(name, color);
    }
    private static void CopyMainTextureUV(Material src, Material dst)
    {
        string from = src.HasProperty("_MainTex") ? "_MainTex" :
                      src.HasProperty("_BaseMap") ? "_BaseMap" : null;
        string to = dst.HasProperty("_MainTex") ? "_MainTex" :
                    dst.HasProperty("_BaseMap") ? "_BaseMap" : null;
        if (from == null || to == null) return;
        dst.SetTextureScale(to, src.GetTextureScale(from));
        dst.SetTextureOffset(to, src.GetTextureOffset(from));
    }
    private static void CopyTextureIfPossible(Material src, Material dest, string name)
    {
        if (src.HasProperty(name) && dest.HasProperty(name)) dest.SetTexture(name, src.GetTexture(name));
    }
    private static void CopyColorIfPossible(Material src, Material dest, string name)
    {
        if (src.HasProperty(name) && dest.HasProperty(name)) dest.SetColor(name, src.GetColor(name));
    }
    private static void CopyFloatIfPossible(Material src, Material dest, string name)
    {
        if (src.HasProperty(name) && dest.HasProperty(name)) dest.SetFloat(name, src.GetFloat(name));
    }
    private static string CreateOutputFolder(string avatarName)
    {
        string root = "Assets/L9_Quest_Materials";
        if (!AssetDatabase.IsValidFolder(root)) AssetDatabase.CreateFolder("Assets", "L9_Quest_Materials");
        string prefix = Sanitize(avatarName);
        if (prefix.Length > 48) prefix = prefix.Substring(0, 48);
        string suffix = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string folderName = prefix + "_" + suffix;
        string path = root + "/" + folderName;
        int index = 2;
        while (AssetDatabase.IsValidFolder(path)) path = root + "/" + folderName + "_" + index++;
        AssetDatabase.CreateFolder(root, Path.GetFileName(path));
        return path;
    }
    private static string Sanitize(string name)
    {
        if (string.IsNullOrEmpty(name)) return "Material";
        foreach (char invalid in Path.GetInvalidFileNameChars()) name = name.Replace(invalid, '_');
        name = name.Replace('/', '_').Replace('\\', '_').Replace(':', '_').Trim();
        return string.IsNullOrWhiteSpace(name) ? "Material" : name;
    }
    private static string ToAbsolutePath(string projectPath)
    {
        return Path.Combine(Directory.GetParent(Application.dataPath).FullName,
            projectPath.Replace('/', Path.DirectorySeparatorChar));
    }
    private static string GetPath(Transform item, Transform root)
    {
        if (item == root) return root.name;
        var parts = new List<string>();
        for (Transform current = item; current != null && current != root; current = current.parent)
            parts.Add(current.name);
        parts.Reverse();
        return root.name + "/" + string.Join("/", parts.ToArray());
    }
}
#endif
