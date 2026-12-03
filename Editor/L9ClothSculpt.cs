#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public sealed class L9ClothSculpt : EditorWindow {
    [MenuItem("L9/Cloth Sculpt - Ajustar ropa")]
    public static void Open(){GetWindow<L9ClothSculpt>("L9 Cloth Sculpt");}
    [SerializeField] Renderer target;
    [SerializeField] Mesh original, working;
    [SerializeField] float radius=.065f, strength=1f, smoothStrength=.45f;
    [SerializeField] int iterations=8;
    [SerializeField] bool connected=true, lockBorder=true, recalcNormals=false, smoothLocal=false, freeDrag=true;
    int selected=-1; bool picking=true, dragging;
    Vector3[] dragBase; Vector3 dragStart; float[] dragWeights; Matrix4x4[] dragInverse;
    int undoGroup;
    Mesh baked;
    Vector3[] world;
    Topology topo;
    Mesh cachedMesh;
    string status="Selecciona una prenda y crea una copia editable.";
    Vector2 scroll;
    Mesh Current {get { if(target is SkinnedMeshRenderer sk)return sk.sharedMesh; return target ? target.GetComponent<MeshFilter>()?.sharedMesh : null; }}
    UnityEngine.Object MeshOwner => target is SkinnedMeshRenderer ? (UnityEngine.Object)target : target ? target.GetComponent<MeshFilter>() : null;
    void Assign(Mesh mesh){if(target is SkinnedMeshRenderer sk)sk.sharedMesh=mesh;else target.GetComponent<MeshFilter>().sharedMesh=mesh;}
    bool Ready => target && working && Current==working && !EditorApplication.isPlayingOrWillChangePlaymode;
    void OnEnable(){SceneView.duringSceneGui+=SceneGUI; Undo.undoRedoPerformed+=OnUndo; Selection.selectionChanged+=Repaint;}
    void OnDisable(){SceneView.duringSceneGui-=SceneGUI; Undo.undoRedoPerformed-=OnUndo; Selection.selectionChanged-=Repaint; FinishDrag();if(baked)DestroyImmediate(baked);}
    void OnUndo(){FinishDrag();Invalidate();Repaint();SceneView.RepaintAll();}
    void Invalidate(){world=null;topo=null;cachedMesh=null;selected=-1;}
    void SetTarget(Renderer r){FinishDrag();if(r==target)return;target=r;original=null;working=null;Invalidate();status="Crea una copia editable de la malla.";SceneView.RepaintAll();}
    void OnGUI(){
        scroll=EditorGUILayout.BeginScrollView(scroll);
        EditorGUILayout.LabelField("L9 CLOTH SCULPT",EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("Edita ropa en la escena: pulsa sobre un punto y arrastra las flechas. El radio de influencia deforma suavemente los vértices cercanos. El FBX original no se modifica.",MessageType.Info);
        EditorGUI.BeginChangeCheck();var r=(Renderer)EditorGUILayout.ObjectField("Renderer de la prenda",target,typeof(Renderer),true);if(EditorGUI.EndChangeCheck())SetTarget(r);
        if(GUILayout.Button("Usar objeto seleccionado")){var go=Selection.activeGameObject; if(go){var rs=go.GetComponentsInChildren<Renderer>(true).Where(x=>x is SkinnedMeshRenderer||(x is MeshRenderer&&x.GetComponent<MeshFilter>())).ToArray();if(rs.Length==1)SetTarget(rs[0]);else if(rs.Length>1){var menu=new GenericMenu();foreach(var rr in rs){var local=rr;menu.AddItem(new GUIContent(AnimationUtility.CalculateTransformPath(rr.transform,go.transform)+"/"+rr.name),false,()=>SetTarget(local));}menu.ShowAsContext();}else status="El objeto no contiene una malla editable.";}}
        var m=Current;
        if(m)EditorGUILayout.LabelField("Malla",m.name+" • "+m.vertexCount+" vértices");
        using(new EditorGUI.DisabledScope(!m||EditorApplication.isPlayingOrWillChangePlaymode||Ready)){
            if(GUILayout.Button("Crear copia editable (segura)",GUILayout.Height(28)))BeginEdit();
        }
        if(working&&Current!=working)EditorGUILayout.HelpBox("La referencia de malla ha cambiado. Crea otra copia para editar la malla actual.",MessageType.Warning);
        using(new EditorGUI.DisabledScope(!Ready)){
            EditorGUILayout.Space();EditorGUILayout.LabelField("Mover y moldear",EditorStyles.boldLabel);
            picking=EditorGUILayout.ToggleLeft("Seleccionar punto con clic en la escena",picking);
            freeDrag=EditorGUILayout.ToggleLeft("Arrastre libre (desactiva para usar flechas XYZ)",freeDrag);
            radius=EditorGUILayout.Slider("Radio (metros)",radius,.001f,.40f);
            strength=EditorGUILayout.Slider("Influencia",strength,.01f,1f);
            connected=EditorGUILayout.ToggleLeft("Solo superficie conectada (evita arrastrar capas cercanas)",connected);
            EditorGUILayout.LabelField("Punto",selected<0?"Sin seleccionar":"Vértice "+selected);
            if(GUILayout.Button("Actualizar pose / selección")){Invalidate();SceneView.RepaintAll();}
            EditorGUILayout.Space();EditorGUILayout.LabelField("Suavizar imperfecciones",EditorStyles.boldLabel);
            smoothStrength=EditorGUILayout.Slider("Intensidad",smoothStrength,.02f,.65f);
            iterations=EditorGUILayout.IntSlider("Pasadas",iterations,1,40);
            lockBorder=EditorGUILayout.ToggleLeft("Proteger bordes abiertos",lockBorder);
            smoothLocal=EditorGUILayout.ToggleLeft("Solo alrededor del punto seleccionado",smoothLocal);
            recalcNormals=EditorGUILayout.ToggleLeft("Recalcular normales al editar (puede cambiar costuras)",recalcNormals);
            if(GUILayout.Button(smoothLocal?"Suavizar zona":"Suavizar toda la malla",GUILayout.Height(30)))Smooth();
            EditorGUILayout.Space();EditorGUILayout.BeginHorizontal();
            if(GUILayout.Button("Deshacer"))Undo.PerformUndo();
            if(GUILayout.Button("Rehacer"))Undo.PerformRedo();
            EditorGUILayout.EndHorizontal();
            if(GUILayout.Button("Guardar malla editada")){FinishDrag();EditorUtility.SetDirty(working);AssetDatabase.SaveAssetIfDirty(working);status="Malla guardada. Guarda la escena/prefab para conservar la referencia.";}
            if(GUILayout.Button("Restaurar malla original")&&EditorUtility.DisplayDialog("Restaurar","Volver a asignar la malla original sin borrar la copia editada?","Restaurar","Cancelar")){FinishDrag();Undo.RecordObject(MeshOwner,"L9 Restore Original");Assign(original);PrefabUtility.RecordPrefabInstancePropertyModifications(MeshOwner);UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(target.gameObject.scene);working=null;Invalidate();status="Referencia original restaurada.";}
        }
        EditorGUILayout.HelpBox(status,MessageType.None);
        EditorGUILayout.LabelField("Alt + ratón: navegar • Ctrl+Z: deshacer",EditorStyles.miniLabel);
        EditorGUILayout.EndScrollView();
    }
    void BeginEdit(){
        var m=Current;if(!m||!MeshOwner)return;
        try{if(!m.isReadable){status="La malla no permite lectura. Activa Read/Write en su importador FBX y reimporta.";return;}
            if(Enumerable.Range(0,m.subMeshCount).Any(i=>m.GetTopology(i)!=MeshTopology.Triangles)){status="Solo se admiten mallas de triángulos.";return;}
            var copy=Instantiate(m);copy.name=m.name+"_L9Sculpt";
            if(!AssetDatabase.IsValidFolder("Assets/L9_ClothSculpt_Meshes"))AssetDatabase.CreateFolder("Assets","L9_ClothSculpt_Meshes");
            var safe=string.Concat(copy.name.Select(c=>char.IsLetterOrDigit(c)||c=='_'||c=='-'?c:'_'));
            var path=AssetDatabase.GenerateUniqueAssetPath("Assets/L9_ClothSculpt_Meshes/"+safe+".asset");
            AssetDatabase.CreateAsset(copy,path);
            Undo.RecordObject(MeshOwner,"L9 Assign Editable Mesh");original=m;working=copy;Assign(copy);
            PrefabUtility.RecordPrefabInstancePropertyModifications(MeshOwner);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(target.gameObject.scene);
            Invalidate();status="Copia editable creada: "+path;SceneView.RepaintAll();
        }catch(Exception ex){status=ex.Message;Debug.LogException(ex);}
    }
    void RefreshWorld(){
        if(!Ready)return;
        if(cachedMesh!=working||topo==null){topo=new Topology(working.vertices,working.triangles);cachedMesh=working;}
        Vector3[] v;
        if(target is SkinnedMeshRenderer sk){if(!baked){baked=new Mesh();baked.hideFlags=HideFlags.HideAndDontSave;}sk.BakeMesh(baked);v=baked.vertices;}else v=working.vertices;
        if(v.Length!=working.vertexCount)throw new InvalidOperationException("La malla horneada no coincide con la topología.");
        world=v.Select(x=>target.transform.TransformPoint(x)).ToArray();
    }
    void SceneGUI(SceneView sv){
        if(!Ready)return;var e=Event.current;if(e==null)return;
        try{
            if(world==null)RefreshWorld();
            if(picking&&e.type==EventType.Layout&&!e.alt)HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));
            // The position handle has priority over picking when a handle is under the mouse.
            if(selected>=0&&selected<world.Length){
                var center=dragging?dragStart+currentDelta:world[selected];
                Handles.color=new Color(.25f,.85f,1f,.95f);
                Handles.DrawWireDisc(center,sv.camera.transform.forward,radius);
                Handles.DrawWireDisc(center,Vector3.up,radius);
                Handles.SphereHandleCap(0,center,Quaternion.identity,HandleUtility.GetHandleSize(center)*.07f,EventType.Repaint);
                EditorGUI.BeginChangeCheck();var pos=freeDrag?Handles.FreeMoveHandle(center,HandleUtility.GetHandleSize(center)*.10f,Vector3.zero,Handles.SphereHandleCap):Handles.PositionHandle(center,Quaternion.identity);
                if(EditorGUI.EndChangeCheck()){
                    if(!dragging)StartDrag(center);
                    currentDelta=pos-dragStart;ApplyDrag(currentDelta);
                }
            }
            if(dragging&&(e.rawType==EventType.MouseUp||GUIUtility.hotControl==0))FinishDrag();
            if(picking&&!dragging&&e.type==EventType.MouseDown&&e.button==0&&!e.alt&&GUIUtility.hotControl==0){
                int hit=Pick(HandleUtility.GUIPointToWorldRay(e.mousePosition),e.mousePosition);
                if(hit>=0){selected=hit;e.Use();status="Punto seleccionado. Arrastra las flechas para moldear.";Repaint();sv.Repaint();}
            }
        }catch(Exception ex){status=ex.Message;FinishDrag();Repaint();}
    }
    int Pick(Ray ray,Vector2 mouse){
        int best=-1;float nearest=float.PositiveInfinity;var tri=topo.triangles;
        for(int i=0;i<tri.Length;i+=3){
            var a=world[tri[i]];var b=world[tri[i+1]];var c=world[tri[i+2]];
            if(RayTriangle(ray,a,b,c,out float d)&&d<nearest){nearest=d;var p=ray.GetPoint(d);best=new[]{tri[i],tri[i+1],tri[i+2]}.OrderBy(x=>(world[x]-p).sqrMagnitude).First();}
        }
        if(best>=0)return best;
        float pixels=14;for(int i=0;i<world.Length;i++){if(Vector3.Dot(world[i]-ray.origin,ray.direction)<0)continue;float d=Vector2.Distance(HandleUtility.WorldToGUIPoint(world[i]),mouse);if(d<pixels){pixels=d;best=i;}}return best;
    }
    static bool RayTriangle(Ray r,Vector3 a,Vector3 b,Vector3 c,out float t){t=0;var e=b-a;var f=c-a;var h=Vector3.Cross(r.direction,f);float det=Vector3.Dot(e,h);if(Mathf.Abs(det)<1e-10f)return false;var s=r.origin-a;float u=Vector3.Dot(s,h)/det;if(u<0||u>1)return false;var q=Vector3.Cross(s,e);float v=Vector3.Dot(r.direction,q)/det;if(v<0||u+v>1)return false;t=Vector3.Dot(f,q)/det;return t>0;}
    Vector3 currentDelta;
    void StartDrag(Vector3 center){
        RefreshWorld();dragStart=center;currentDelta=Vector3.zero;dragBase=working.vertices;
        dragWeights=topo.Weights(world,selected,radius,connected);
        dragInverse=InverseSkinMatrices();
        Undo.IncrementCurrentGroup();undoGroup=Undo.GetCurrentGroup();Undo.SetCurrentGroupName("L9 Mold Cloth");Undo.RegisterCompleteObjectUndo(working,"L9 Mold Cloth");dragging=true;
    }
    Matrix4x4[] InverseSkinMatrices(){
        var result=new Matrix4x4[working.vertexCount];
        if(!(target is SkinnedMeshRenderer sk)){for(int i=0;i<result.Length;i++)result[i]=target.transform.worldToLocalMatrix;return result;}
        var bind=working.bindposes;var bones=sk.bones;var transforms=new Matrix4x4[bind.Length];
        for(int i=0;i<bind.Length;i++)transforms[i]=i<bones.Length&&bones[i]?bones[i].localToWorldMatrix*bind[i]:target.transform.localToWorldMatrix;
        var counts=working.GetBonesPerVertex();var weights=working.GetAllBoneWeights();
        try{int offset=0;for(int i=0;i<result.Length;i++){
            Matrix4x4 sum=Matrix4x4.zero;float total=0;int n=i<counts.Length?counts[i]:0;
            for(int j=0;j<n;j++){var w=weights[offset++];if(w.boneIndex<0||w.boneIndex>=transforms.Length)continue;var mat=transforms[w.boneIndex];for(int k=0;k<3;k++)for(int l=0;l<3;l++)sum[k,l]+=mat[k,l]*w.weight;total+=w.weight;}
            sum.m33=1;result[i]=total>.0001f&&Mathf.Abs(sum.determinant)>1e-9f?sum.inverse:target.transform.worldToLocalMatrix;
        }}finally{}return result;
    }
    void ApplyDrag(Vector3 delta){
        var v=(Vector3[])dragBase.Clone();
        // Welded seam vertices use the same base-space displacement.
        foreach(var g in topo.members){int i=g[0];if(dragWeights[i]<=0)continue;Vector3 local=Vector3.zero;foreach(int j in g)local+=dragInverse[j].MultiplyVector(delta);local*=(topo.group[i]==topo.group[selected]?1f:strength)*dragWeights[i]/g.Count;foreach(int j in g)v[j]+=local;}
        SetVertices(v);RefreshWorld();SceneView.RepaintAll();
    }
    void FinishDrag(){if(!dragging)return;dragging=false;Undo.CollapseUndoOperations(undoGroup);dragBase=null;dragWeights=null;dragInverse=null;currentDelta=Vector3.zero;if(working)EditorUtility.SetDirty(working);status="Ajuste aplicado a la copia. Puedes deshacerlo o guardarlo.";Repaint();}
    void SetVertices(Vector3[] v){working.vertices=v;working.RecalculateBounds();if(recalcNormals){working.RecalculateNormals();if(working.uv.Length==working.vertexCount)working.RecalculateTangents();}EditorUtility.SetDirty(working);if(target is SkinnedMeshRenderer sk){var b=sk.localBounds;b.Encapsulate(working.bounds);if(b!=sk.localBounds){Undo.RecordObject(sk,"L9 Expand Bounds");sk.localBounds=b;PrefabUtility.RecordPrefabInstancePropertyModifications(sk);UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(sk.gameObject.scene);}}}
    void Smooth(){try{FinishDrag();RefreshWorld();if(smoothLocal&&selected<0){status="Selecciona un punto primero.";return;}var mask=smoothLocal?topo.Weights(world,selected,radius,connected):null;Undo.RegisterCompleteObjectUndo(working,"L9 Smooth Cloth");SetVertices(topo.Smooth(working.vertices,iterations,smoothStrength,lockBorder,mask));RefreshWorld();SceneView.RepaintAll();status="Suavizado Taubin aplicado. Ctrl+Z para revertir.";}catch(Exception ex){status=ex.Message;Debug.LogException(ex);}}
    public sealed class Topology{
        public readonly int[] triangles, group;
        public readonly List<List<int>> members=new List<List<int>>();
        readonly List<HashSet<int>> adjacent=new List<HashSet<int>>();
        readonly HashSet<int> borders=new HashSet<int>();
        public Topology(Vector3[] v,int[] tri){
            triangles=tri;group=new int[v.Length];var lookup=new Dictionary<Vector3Int,int>();
            for(int i=0;i<v.Length;i++){var p=v[i];var key=new Vector3Int(Mathf.RoundToInt(p.x*100000),Mathf.RoundToInt(p.y*100000),Mathf.RoundToInt(p.z*100000));if(!lookup.TryGetValue(key,out int k)){k=members.Count;lookup[key]=k;members.Add(new List<int>());adjacent.Add(new HashSet<int>());}group[i]=k;members[k].Add(i);}
            var edges=new Dictionary<long,int>();void Edge(int a,int b){a=group[a];b=group[b];if(a==b)return;adjacent[a].Add(b);adjacent[b].Add(a);long key=((long)Math.Min(a,b)<<32)|(uint)Math.Max(a,b);edges.TryGetValue(key,out int n);edges[key]=n+1;}
            for(int i=0;i<tri.Length;i+=3){Edge(tri[i],tri[i+1]);Edge(tri[i+1],tri[i+2]);Edge(tri[i+2],tri[i]);}
            foreach(var e in edges)if(e.Value==1){borders.Add((int)(e.Key>>32));borders.Add((int)e.Key);}
        }
        public float[] Weights(Vector3[] world,int selection,float radius,bool connected){
            int n=members.Count,start=group[selection];var dist=Enumerable.Repeat(float.PositiveInfinity,n).ToArray();
            if(!connected){for(int i=0;i<n;i++)dist[i]=Vector3.Distance(world[selection],world[members[i][0]]);}
            else {var q=new SortedSet<(float d,int id)>();dist[start]=0;q.Add((0,start));while(q.Count>0){var a=q.Min;q.Remove(a);if(a.d>radius)break;if(a.d!=dist[a.id])continue;foreach(int b in adjacent[a.id]){float d=a.d+Vector3.Distance(world[members[a.id][0]],world[members[b][0]]);if(d>=dist[b]||d>radius)continue;dist[b]=d;q.Add((d,b));}}}
            var w=new float[world.Length];for(int i=0;i<w.Length;i++){float t=1-Mathf.Clamp01(dist[group[i]]/Mathf.Max(radius,.00001f));w[i]=t*t*(3-2*t);}return w;
        }
        public Vector3[] Smooth(Vector3[] v,int steps,float alpha,bool protect,float[] mask){
            var x=members.Select(g=>g.Select(i=>v[i]).Aggregate(Vector3.zero,(a,b)=>a+b)/g.Count).ToArray();var start=(Vector3[])x.Clone();
            void Pass(float f){var y=(Vector3[])x.Clone();for(int i=0;i<x.Length;i++){if(adjacent[i].Count==0||(protect&&borders.Contains(i)))continue;float w=mask==null?1:mask[members[i][0]];if(w<=0)continue;var mean=Vector3.zero;foreach(int j in adjacent[i])mean+=x[j];mean/=adjacent[i].Count;y[i]=x[i]+(mean-x[i])*f*w;}x=y;}
            for(int s=0;s<steps;s++){Pass(alpha);Pass(-alpha*1.04f);}
            var result=(Vector3[])v.Clone();for(int i=0;i<v.Length;i++)result[i]+=x[group[i]]-start[group[i]];return result;
        }
    }
    [MenuItem("L9/Cloth Sculpt - Autoprueba")]
    public static void SelfTest(){
        var v=new[]{new Vector3(0,0,0),new Vector3(1,0,0),new Vector3(1,1,0),new Vector3(0,1,0),new Vector3(.5f,.5f,.4f),new Vector3(0,0,0),new Vector3(9,9,9)};
        var t=new Topology(v,new[]{0,1,4,1,2,4,2,3,4,3,5,4});
        var w=t.Weights(v,0,2,true);var s=t.Smooth(v,8,.45f,true,null);
        if(w[0]!=1||w[5]!=1||w[6]!=0||s[4].z>=v[4].z||s[0]!=v[0]||s[5]!=v[5]||s[6]!=v[6]||s.Length!=v.Length)throw new Exception("L9 Cloth Sculpt self-test failed");
        Debug.Log("L9 Cloth Sculpt PASS: connected falloff, welded seams, smoothing, fixed boundaries, disconnected protection.");
    }
}
#endif
