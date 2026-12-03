#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class L9MoverObjetoPlayMode {
 [Serializable] public class Entry {
  public string id,scene,path,parent,rootPath,originalName; public bool linkedBaseline; public Vector3 linkedPosition,linkedScale; public Quaternion linkedRotation;
  public Vector3 originalPosition,position,originalScale,scale;
  public Quaternion originalRotation,rotation;
  public bool tracked,savePosition,saveRotation,saveScale; public bool hold=true; public Vector3 previewPosition,previewScale; public Quaternion previewRotation; public string previewPath; public bool previewCaptured,previewSuspended; public bool relativeEnabled=true,relativeCaptured,previewP,previewR,previewS; public string referencePath,sourceSignature; public Vector3 relativePosition; public Quaternion relativeRotation; [NonSerialized] public double nextSignature; [NonSerialized] public bool matching;
 }
 [Serializable] class Journal {public string phase; public List<Entry> entries=new List<Entry>();}
 static readonly string FilePath=Path.GetFullPath("Library/L9MoverObjetoPlayMode/session.json");
 static readonly string RelativeFile=Path.GetFullPath("ProjectSettings/L9MoverObjetoPlayMode.relative.json"); static Journal data; static Dictionary<string,Entry> index; static bool applying; static readonly Dictionary<int,Transform> live=new Dictionary<int,Transform>(); static double nextHold;
 public static string Status{get;private set;}="Sin cambios pendientes.";
 static L9MoverObjetoPlayMode(){EditorApplication.playModeStateChanged+=State;Undo.postprocessModifications+=Modified;EditorApplication.update+=Maintain;Camera.onPreCull+=BeforeCamera;UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering+=BeforeSRP;AssemblyReloadEvents.beforeAssemblyReload+=RemoveLoop;Load();if(EditorApplication.isPlaying)InstallLoop();if(!EditorApplication.isPlayingOrWillChangePlaymode&&data!=null&&data.phase=="pending")EditorApplication.delayCall+=Restore;}
 static string PathOf(Transform t){var parts=new List<string>();while(t){parts.Add(Uri.EscapeDataString(t.name));t=t.parent;}parts.Reverse();return string.Join("/",parts);}
 static string ParentOf(Transform t)=>t.parent?PathOf(t.parent):"";
 static string Key(string s,string p)=>s+"|"+p;
 static void Reindex(){index=new Dictionary<string,Entry>();if(data!=null)foreach(var e in data.entries)index[Key(e.scene,e.path)]=e;}
 static void Load(){try{data=File.Exists(FilePath)?JsonUtility.FromJson<Journal>(File.ReadAllText(FilePath)):null;Reindex();}catch(Exception e){data=null;Reindex();Debug.LogError("[L9Mover] "+e.Message);}}
  static void Save(){Directory.CreateDirectory(Path.GetDirectoryName(FilePath));string tmp=FilePath+"."+Guid.NewGuid().ToString("N")+".tmp";var payload=JsonUtility.ToJson(data);File.WriteAllText(tmp,payload);try{for(int i=0;i<4;i++){try{if(File.Exists(FilePath))File.Replace(tmp,FilePath,FilePath+".previous");else File.Move(tmp,FilePath);return;}catch(IOException){if(!File.Exists(tmp)&&File.Exists(FilePath)&&File.ReadAllText(FilePath)==payload)return;if(i<3)System.Threading.Thread.Sleep(20);}}if(File.Exists(FilePath))File.Copy(FilePath,FilePath+".previous",true);File.Copy(tmp,FilePath,true);if(File.ReadAllText(FilePath)!=payload)throw new IOException("Journal verification failed");}finally{if(File.Exists(tmp))File.Delete(tmp);}}
 public static void SetHold(Transform t,bool value){var e=Resolve(t);if(e==null)return;e.hold=value;e.previewSuspended=false;Save();}
 static string Signature(Transform t, out Transform[] sources){sources=Sources(t).ToArray();return string.Join("|",sources.Select(x=>Resolve(x)?.id??PathOf(x)).OrderBy(x=>x));}
 static Transform Reference(Transform t,Transform[] sources){var root=t.root;var animator=root.GetComponent<Animator>();if(animator&&animator.isHuman){var bones=new HashSet<Transform>();for(int i=0;i<(int)HumanBodyBones.LastBone;i++){var bone=animator.GetBoneTransform((HumanBodyBones)i);if(bone)bones.Add(bone);}foreach(var src in sources.Reverse()){for(var a=src;a&&a!=root;a=a.parent)if(bones.Contains(a)&&a!=t&&!a.IsChildOf(t))return a;}}return root;}
 static Transform FindPath(Transform root,string path){if(PathOf(root)==path)return root;var basePath=PathOf(root)+"/";if(!path.StartsWith(basePath,StringComparison.Ordinal))return null;return root.Find(string.Join("/",path.Substring(basePath.Length).Split('/').Select(Uri.UnescapeDataString)));}
 public static void SetRelative(Transform t,bool value){var e=Resolve(t);if(e==null)return;e.relativeEnabled=value;if(!value){e.relativeCaptured=false;e.previewSuspended=false;if(e.previewCaptured){e.previewPosition=t.localPosition;e.previewRotation=t.localRotation;e.previewScale=t.localScale;}}Save();}
 static void CaptureRelative(Transform t,Entry e,bool pos,bool rot,bool scl){if(!e.relativeEnabled||IsLinked(t,e)||!t.parent||!t.gameObject.activeInHierarchy){e.relativeCaptured=false;return;}var sig=Signature(t,out var sources);if(sources.Length==0){e.relativeCaptured=false;return;}var r=Reference(t,sources);if(!r||r==t){e.relativeCaptured=false;return;}bool changed=!e.relativeCaptured||e.sourceSignature!=sig||e.referencePath!=PathOf(r);e.referencePath=PathOf(r);e.sourceSignature=sig;e.relativeCaptured=true;e.matching=true;e.nextSignature=EditorApplication.timeSinceStartup+.15;if(pos||changed)e.relativePosition=r.InverseTransformPoint(t.position);if(rot||changed)e.relativeRotation=Quaternion.Inverse(r.rotation)*t.rotation;}
 static Journal ReadRelative(){try{return File.Exists(RelativeFile)?JsonUtility.FromJson<Journal>(File.ReadAllText(RelativeFile)):new Journal();}catch(Exception ex){Debug.LogWarning("[L9Mover] Ajustes relativos: "+ex.Message);return new Journal();}}
 static void LoadRelative(Journal next){var saved=ReadRelative();if(saved==null||saved.entries==null)return;var lookup=saved.entries.GroupBy(x=>x.id).ToDictionary(x=>x.Key,x=>x.Last());foreach(var e in next.entries){if(!lookup.TryGetValue(e.id,out var a)||a.path!=e.path||!a.relativeCaptured||!a.hold)continue;if((a.previewP&&Vector3.Distance(e.originalPosition,a.position)>1e-5f)||(a.previewR&&Quaternion.Angle(e.originalRotation,a.rotation)>.02f)||(a.previewS&&Vector3.Distance(e.originalScale,a.scale)>1e-5f))continue;e.relativeEnabled=a.relativeEnabled;e.relativeCaptured=true;e.referencePath=a.referencePath;e.sourceSignature=a.sourceSignature;e.relativePosition=a.relativePosition;e.relativeRotation=a.relativeRotation;e.previewP=a.previewP;e.previewR=a.previewR;e.previewS=a.previewS;e.previewCaptured=true;e.previewPath=e.path;e.previewPosition=e.originalPosition;e.previewRotation=e.originalRotation;e.previewScale=e.originalScale;}}
 static void PersistRelative(Entry e){var saved=ReadRelative()??new Journal();saved.entries.RemoveAll(x=>x.id==e.id);if(e.relativeCaptured&&e.hold&&e.relativeEnabled)saved.entries.Add(e);var json=JsonUtility.ToJson(saved,true);var tmp=RelativeFile+".tmp";File.WriteAllText(tmp,json);if(File.Exists(RelativeFile))File.Copy(RelativeFile,RelativeFile+".previous",true);File.Copy(tmp,RelativeFile,true);File.Delete(tmp);}
 static void Maintain(){MaintainCore(false);} static void BeforeCamera(Camera camera){if(EditorApplication.isPlaying)MaintainCore(true);} static void BeforeSRP(UnityEngine.Rendering.ScriptableRenderContext ctx,Camera camera){if(EditorApplication.isPlaying)MaintainCore(true);} static void LateMaintain(){MaintainCore(true);}
 static void MaintainCore(bool force){
  if(applying||!EditorApplication.isPlaying||EditorApplication.isPaused||data==null||data.phase!="playing"||(!force&&EditorApplication.timeSinceStartup<nextHold))return;nextHold=EditorApplication.timeSinceStartup+.005;
  if(!data.entries.Any(x=>x.hold&&!x.previewSuspended&&x.previewCaptured&&(x.previewP||x.previewR||x.previewS||x.savePosition||x.saveRotation||x.saveScale)))return;
  applying=true;try{foreach(var e in data.entries.Where(x=>x.hold&&!x.previewSuspended&&x.previewCaptured&&(x.previewP||x.previewR||x.previewS||x.savePosition||x.saveRotation||x.saveScale))){
    Transform t=null;foreach(var kv in live){if(kv.Value&&PathOf(kv.Value)==e.previewPath&&kv.Value.gameObject.scene.path==e.scene){t=kv.Value;break;}}
    if(!t){var scene=SceneManager.GetSceneByPath(e.scene);if(!scene.IsValid()||!scene.isLoaded)continue;var matches=scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<Transform>(true)).Where(x=>PathOf(x)==e.previewPath).Take(2).ToArray();if(matches.Length!=1)continue;t=matches[0];live[t.GetInstanceID()]=t;}
    if(!t.gameObject.activeInHierarchy){e.nextSignature=0;continue;}if(Resolve(t)!=e)continue;
    if(Selection.activeTransform==t&&GUIUtility.hotControl!=0)continue;
    bool relative=false;Transform reference=null;
    if(e.relativeCaptured&&e.relativeEnabled){if(EditorApplication.timeSinceStartup>=e.nextSignature){e.matching=Signature(t,out var ignored)==e.sourceSignature;e.nextSignature=EditorApplication.timeSinceStartup+.15;}if(e.matching){reference=FindPath(t.root,e.referencePath);relative=reference&&reference!=t&&!reference.IsChildOf(t);}}
    if(relative){if(e.previewR||e.saveRotation)t.rotation=reference.rotation*e.relativeRotation;if(e.previewP||e.savePosition)t.position=reference.TransformPoint(e.relativePosition);}
    else{if((e.previewP||e.savePosition)&&(t.localPosition-e.previewPosition).sqrMagnitude>1e-12f)t.localPosition=e.previewPosition;if((e.previewR||e.saveRotation)&&Quaternion.Angle(t.localRotation,e.previewRotation)>.005f)t.localRotation=e.previewRotation;}
    if((e.previewS||e.saveScale)&&(t.localScale-e.previewScale).sqrMagnitude>1e-12f)t.localScale=e.previewScale;
   }}catch(Exception ex){Debug.LogWarning("[L9Mover] Preview: "+ex.Message);}finally{applying=false;}
 }
 sealed class L9AfterPhysicsMarker{}
 static UnityEngine.LowLevel.PlayerLoopSystem Strip(UnityEngine.LowLevel.PlayerLoopSystem node){if(node.subSystemList!=null)node.subSystemList=node.subSystemList.Where(x=>x.type!=typeof(L9AfterPhysicsMarker)).Select(Strip).ToArray();return node;}
 static UnityEngine.LowLevel.PlayerLoopSystem Add(UnityEngine.LowLevel.PlayerLoopSystem node){if(node.type==typeof(UnityEngine.PlayerLoop.PostLateUpdate)){var children=(node.subSystemList??new UnityEngine.LowLevel.PlayerLoopSystem[0]).ToList();children.Insert(0,new UnityEngine.LowLevel.PlayerLoopSystem{type=typeof(L9AfterPhysicsMarker),updateDelegate=LateMaintain});children.Add(new UnityEngine.LowLevel.PlayerLoopSystem{type=typeof(L9AfterPhysicsMarker),updateDelegate=LateMaintain});node.subSystemList=children.ToArray();}else if(node.subSystemList!=null)node.subSystemList=node.subSystemList.Select(Add).ToArray();return node;}
 static void InstallLoop(){try{var loop=Strip(UnityEngine.LowLevel.PlayerLoop.GetCurrentPlayerLoop());UnityEngine.LowLevel.PlayerLoop.SetPlayerLoop(Add(loop));}catch(Exception ex){Debug.LogWarning("[L9Mover] Late update: "+ex.Message);}}
 static void RemoveLoop(){try{UnityEngine.LowLevel.PlayerLoop.SetPlayerLoop(Strip(UnityEngine.LowLevel.PlayerLoop.GetCurrentPlayerLoop()));}catch(Exception ex){Debug.LogWarning("[L9Mover] Remove loop: "+ex.Message);}}
 static void State(PlayModeStateChange state){try{
  if(state==PlayModeStateChange.ExitingEditMode)Snapshot();
  else if(state==PlayModeStateChange.EnteredPlayMode){Load();InstallLoop();}
  else if(state==PlayModeStateChange.ExitingPlayMode){RemoveLoop();if(data!=null){data.phase="pending";Save();}}
  else if(state==PlayModeStateChange.EnteredEditMode){Load();EditorApplication.delayCall+=Restore;}
 }catch(Exception e){Debug.LogError("[L9Mover] "+e);}}
 static void Snapshot(){live.Clear();
  if(data!=null&&data.phase=="pending"&&Pending>0){EditorApplication.isPlaying=false;throw new InvalidOperationException("Recupera o descarta los cambios pendientes antes de entrar en Play Mode.");}
  var list=new List<Transform>();for(int i=0;i<SceneManager.sceneCount;i++){var s=SceneManager.GetSceneAt(i);if(!s.isLoaded||string.IsNullOrEmpty(s.path)||!s.path.StartsWith("Assets/"))continue;foreach(var r in s.GetRootGameObjects())list.AddRange(r.GetComponentsInChildren<Transform>(true));}
  var ids=new GlobalObjectId[list.Count];GlobalObjectId.GetGlobalObjectIdsSlow(list.Cast<UnityEngine.Object>().ToArray(),ids);
  var next=new Journal{phase="playing"};var duplicates=new HashSet<string>(list.GroupBy(t=>Key(t.gameObject.scene.path,PathOf(t))).Where(q=>q.Count()!=1).Select(q=>q.Key));
  for(int i=0;i<list.Count;i++){var t=list[i];var path=PathOf(t);var scene=t.gameObject.scene.path;if(ids[i].targetObjectId==0||duplicates.Contains(Key(scene,path)))continue;next.entries.Add(new Entry{id=ids[i].ToString(),scene=scene,path=path,parent=ParentOf(t),rootPath=PathOf(t.root),originalName=t.name,originalPosition=t.localPosition,originalRotation=t.localRotation,position=t.localPosition,rotation=t.localRotation,originalScale=t.localScale,scale=t.localScale,hold=true});}
  LoadRelative(next);data=next;Reindex();Save();Status="Objetos originales registrados: "+data.entries.Count;
 }
 public static Entry Resolve(Transform t){
  if(!t||data==null||data.phase!="playing"||!EditorApplication.isPlaying||!t.gameObject.scene.IsValid())return null;
  if(!index.TryGetValue(Key(t.gameObject.scene.path,PathOf(t)),out var e)){var match=System.Text.RegularExpressions.Regex.Match(t.name,@"^\[VF\d+\]\s+(.+)$");if(!match.Success)return null;var name=match.Groups[1].Value;var candidates=data.entries.Where(x=>x.scene==t.gameObject.scene.path&&x.rootPath==PathOf(t.root)&&x.originalName==name).ToArray();if(candidates.Length!=1)return null;return candidates[0];}
  for(var p=t;p;p=p.parent){IEnumerable<Transform> siblings=p.parent?p.parent.Cast<Transform>():p.gameObject.scene.GetRootGameObjects().Select(x=>x.transform);if(siblings.Count(x=>x.name==p.name)!=1)return null;}
  if(ParentOf(t)!=e.parent)return null;return e;
 }
 public static IEnumerable<Transform> Sources(Transform t){
  var result=new List<Transform>();var seen=new HashSet<Transform>();var queue=new Queue<Transform>();for(var p=t;p;p=p.parent)queue.Enqueue(p);
  while(queue.Count>0&&seen.Count<300){var p=queue.Dequeue();if(!p||!seen.Add(p))continue;foreach(var c in p.GetComponents<Component>()){
   if(!c||!c.GetType().Name.Contains("ParentConstraint"))continue;
   if(c is Behaviour bh&&!bh.enabled)continue;
   var so=new SerializedObject(c);var active=so.FindProperty("IsActive");var weight=so.FindProperty("GlobalWeight");var freeze=so.FindProperty("FreezeToWorld");if(active!=null&&!active.boolValue||weight!=null&&weight.floatValue<.9f||freeze!=null&&freeze.boolValue)continue;
   var sources=new List<Transform>();if(c is UnityEngine.Animations.IConstraint uc){if(!uc.constraintActive||uc.weight<.9f)continue;for(int i=0;i<uc.sourceCount;i++){var a=uc.GetSource(i);if(a.sourceTransform&&a.weight>.95f)sources.Add(a.sourceTransform);}}
   else{var it=so.GetIterator();while(it.Next(true)){if(it.propertyType!=SerializedPropertyType.ObjectReference||!it.propertyPath.EndsWith("SourceTransform",StringComparison.Ordinal)||!(it.objectReferenceValue is Transform a))continue;var w=so.FindProperty(it.propertyPath.Substring(0,it.propertyPath.Length-"SourceTransform".Length)+"Weight");if(w!=null&&w.floatValue>.95f)sources.Add(a);}}
   if(sources.Distinct().Count()!=1)continue;foreach(var src in sources){for(var a=src;a;a=a.parent){queue.Enqueue(a);if(a==src||a.name.StartsWith("[VF")){if(Resolve(a)!=null&&!result.Contains(a))result.Add(a);}}}
  }}return result;
 }
 // Rank only sources actually reached through active constraints. Prefer the original
 // attachment point over the intermediary solver and animation containers.
 public static int AnchorScore(string name,bool linked){
  if(string.IsNullOrEmpty(name))return -1;
  if(System.Text.RegularExpressions.Regex.IsMatch(name,@"^MagicW_(Hand[RL]|Equip[12]|FollowerTarget)$",System.Text.RegularExpressions.RegexOptions.IgnoreCase))return 120;
  if(System.Text.RegularExpressions.Regex.IsMatch(name,@"^(Staff|Wand|Book)_(R_Hand|L_Hand|Chest|Hip)$",System.Text.RegularExpressions.RegexOptions.IgnoreCase))return 120;
  if(System.Text.RegularExpressions.Regex.IsMatch(name,@"^Spell_Hand_[RL]_Target$",System.Text.RegularExpressions.RegexOptions.IgnoreCase)||name=="Follower Target")return 120;
  if(System.Text.RegularExpressions.Regex.IsMatch(name,@"container|^EndTarget$|^Hand[RL]$|^Follow_Target$|World_Constraint|SimulateWeight|^Animation\d*$",System.Text.RegularExpressions.RegexOptions.IgnoreCase))return 0;
  if(linked)return 90;
  if(System.Text.RegularExpressions.Regex.IsMatch(name,@"anchor|attach|mount|socket|grip|holster",System.Text.RegularExpressions.RegexOptions.IgnoreCase))return 70;
  return 20;
 }
 public static Transform BestAnchor(Transform t,out Transform[] candidates){
  candidates=Sources(t).Where(a=>a&&a!=t&&!a.IsChildOf(t)&&Resolve(a)!=null).Distinct().ToArray();
  var ranked=candidates.Select(a=>new{target=a,score=AnchorScore(Resolve(a).originalName,IsLinked(a,Resolve(a)))}).OrderByDescending(x=>x.score).ToArray();
  if(ranked.Length==0||ranked[0].score<20)return null;
  if(ranked.Length==1)return ranked[0].target;
  if(ranked[0].score>=70&&ranked[0].score>ranked[1].score)return ranked[0].target;
  return null;
 }
 public static int Pending=>data==null?0:data.entries.Count(e=>e.savePosition||e.saveRotation||e.saveScale);
 public static int Tracked=>data==null?0:data.entries.Count(e=>e.tracked);
 public static bool Valid(Vector3 p)=>!(float.IsNaN(p.x)||float.IsInfinity(p.x)||float.IsNaN(p.y)||float.IsInfinity(p.y)||float.IsNaN(p.z)||float.IsInfinity(p.z));
 public static bool IsLinked(Transform t,Entry e)=>e!=null&&PathOf(t)!=e.path; public static void PrepareLinked(Transform t,Entry e){if(!IsLinked(t,e)||e.linkedBaseline)return;e.linkedPosition=t.localPosition;e.linkedRotation=t.localRotation;e.linkedScale=t.localScale;e.linkedBaseline=true;Save();} public static void Track(Transform t,bool value){var e=Resolve(t);if(e==null)return;if(value)PrepareLinked(t,e);e.tracked=value;Save();}
 public static void Capture(Transform t,bool pos,bool rot,bool scl=false){
  var e=Resolve(t);if(e==null)throw new InvalidOperationException("No existe un original inequívoco en la escena guardada.");
  if(pos&&!Valid(t.localPosition))throw new InvalidOperationException("Posición inválida.");
  var q=t.localRotation;if(rot&&(!Valid(new Vector3(q.x,q.y,q.z))||float.IsNaN(q.w)||float.IsInfinity(q.w)))throw new InvalidOperationException("Rotación inválida.");
  if(scl&&!Valid(t.localScale))throw new InvalidOperationException("Escala invalida.");
  if(IsLinked(t,e)){
   if(!e.linkedBaseline)throw new InvalidOperationException("Selecciona el anclaje antes de editarlo.");
   if(Mathf.Abs(e.linkedScale.x)<1e-8f||Mathf.Abs(e.linkedScale.y)<1e-8f||Mathf.Abs(e.linkedScale.z)<1e-8f)throw new InvalidOperationException("Escala inicial no invertible.");
   var ratio=new Vector3(e.originalScale.x/e.linkedScale.x,e.originalScale.y/e.linkedScale.y,e.originalScale.z/e.linkedScale.z);
   if(pos){e.position=e.originalPosition+e.originalRotation*Vector3.Scale(ratio,Quaternion.Inverse(e.linkedRotation)*(t.localPosition-e.linkedPosition));e.savePosition=true;}
   if(rot){e.rotation=e.originalRotation*Quaternion.Inverse(e.linkedRotation)*q;e.saveRotation=true;}
   if(scl){e.scale=Vector3.Scale(t.localScale,ratio);e.saveScale=true;}
  }else{if(pos){e.position=t.localPosition;e.savePosition=true;}if(rot){e.rotation=q;e.saveRotation=true;}if(scl){e.scale=t.localScale;e.saveScale=true;}}e.previewCaptured=true;e.previewSuspended=false;e.previewPath=PathOf(t);live[t.GetInstanceID()]=t;if(pos){e.previewPosition=t.localPosition;e.previewP=true;}if(rot){e.previewRotation=t.localRotation;e.previewR=true;}if(scl){e.previewScale=t.localScale;e.previewS=true;}CaptureRelative(t,e,pos,rot,scl);Save();Status="Preparado: "+t.name+" ("+(pos?"posición ":"")+(rot?"rotación":"")+")";
 }
 public static void Discard(Transform t){var e=Resolve(t);if(e==null)return;e.savePosition=false;e.saveRotation=false;e.saveScale=false;e.tracked=false;e.previewCaptured=false;e.relativeCaptured=false;Save();Status="Cambios descartados: "+t.name;}
 public static void DiscardAll(){if(data==null)return;foreach(var e in data.entries){e.savePosition=false;e.saveRotation=false;e.saveScale=false;e.tracked=false;e.previewCaptured=false;}Save();Status="Cambios pendientes descartados.";}
 static UndoPropertyModification[] Modified(UndoPropertyModification[] mods){
  if(applying||!EditorApplication.isPlaying||data==null||data.phase!="playing")return mods;
  try{foreach(var q in mods.Where(m=>m.currentValue!=null&&m.currentValue.target is Transform).GroupBy(m=>(Transform)m.currentValue.target)){
    var e=Resolve(q.Key);if(e==null)continue;
    bool pos=q.Any(m=>m.currentValue.propertyPath.StartsWith("m_LocalPosition",StringComparison.Ordinal));
    bool rot=q.Any(m=>m.currentValue.propertyPath.StartsWith("m_LocalRotation",StringComparison.Ordinal)||m.currentValue.propertyPath.StartsWith("m_LocalEulerAnglesHint",StringComparison.Ordinal));
    bool scl=q.Any(m=>m.currentValue.propertyPath.StartsWith("m_LocalScale",StringComparison.Ordinal));if(pos||rot||scl){if(e.tracked)Capture(q.Key,pos,rot,scl);else if(e.previewCaptured&&Selection.activeTransform==q.Key&&((pos&&Vector3.Distance(q.Key.localPosition,e.previewPosition)>1e-5f)||(rot&&Quaternion.Angle(q.Key.localRotation,e.previewRotation)>.02f)||(scl&&Vector3.Distance(q.Key.localScale,e.previewScale)>1e-5f))){e.previewSuspended=true;Save();}}
  }}catch(Exception e){Debug.LogError("[L9Mover] "+e.Message);}return mods;
 }
 public static void Restore(){
  if(applying||EditorApplication.isPlayingOrWillChangePlaymode||data==null||data.phase!="pending")return;
  applying=true;try{
   var pending=data.entries.Where(e=>e.savePosition||e.saveRotation||e.saveScale).ToArray();
   if(pending.Length==0){data=null;Reindex();if(File.Exists(FilePath))File.Delete(FilePath);return;}
   int ok=0;var scenes=new Dictionary<Scene,bool>();var done=new List<Entry>();
   foreach(var e in pending){
    if(!GlobalObjectId.TryParse(e.id,out var id))continue;
    var t=GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) as Transform;
    if(!t||t.gameObject.scene.path!=e.scene||PathOf(t)!=e.path||ParentOf(t)!=e.parent){Debug.LogWarning("[L9Mover] No se pudo resolver: "+e.scene+" "+e.path);continue;}
    if((e.savePosition&&(t.localPosition-e.originalPosition).sqrMagnitude>1e-10f&&(t.localPosition-e.position).sqrMagnitude>1e-10f)||(e.saveRotation&&Quaternion.Angle(t.localRotation,e.originalRotation)>.01f&&Quaternion.Angle(t.localRotation,e.rotation)>.01f)||(e.saveScale&&(t.localScale-e.originalScale).sqrMagnitude>1e-10f&&(t.localScale-e.scale).sqrMagnitude>1e-10f)){Debug.LogWarning("[L9Mover] Conflicto: "+t.name);continue;}
    var s=t.gameObject.scene;if(!scenes.ContainsKey(s)){var dir=Path.GetFullPath("Library/L9MoverObjetoPlayMode/Backups");Directory.CreateDirectory(dir);File.Copy(s.path,Path.Combine(dir,DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff")+"_"+Guid.NewGuid().ToString("N").Substring(0,8)+"_"+Path.GetFileName(s.path)));scenes[s]=s.isDirty;}
    Undo.RecordObject(t,"L9MoverObjetoPlayMode");if(e.savePosition)t.localPosition=e.position;if(e.saveRotation)t.localRotation=e.rotation;if(e.saveScale)t.localScale=e.scale;PrefabUtility.RecordPrefabInstancePropertyModifications(t);EditorUtility.SetDirty(t);EditorSceneManager.MarkSceneDirty(s);done.Add(e);ok++;
   }
   Undo.FlushUndoRecordObjects();
   foreach(var pair in scenes){if(pair.Value){Debug.LogWarning("[L9Mover] Escena con otros cambios: usa Ctrl+S para conservar todo: "+pair.Key.path);continue;}if(!EditorSceneManager.SaveScene(pair.Key))Debug.LogWarning("[L9Mover] No se pudo guardar: "+pair.Key.path);}
   foreach(var e in done){var s=SceneManager.GetSceneByPath(e.scene);if(s.IsValid()&&!s.isDirty){PersistRelative(e);e.savePosition=false;e.saveRotation=false;e.saveScale=false;e.tracked=false;e.previewCaptured=false;}}
   int remaining=Pending;Status="Aplicados "+ok+" objeto(s). Pendientes de resolver/guardar: "+remaining;Debug.Log("[L9Mover] "+Status);if(remaining==0){data=null;Reindex();File.Delete(FilePath);}else Save();
  }catch(Exception e){Status="Error: "+e.Message;Debug.LogError("[L9Mover] "+e);}finally{applying=false;}
 }
}
public class L9MoverObjetoPlayModeWindow:EditorWindow{
 bool world;
 [MenuItem("L9/L9MoverObjetoPlayMode")]public static void Open(){var w=GetWindow<L9MoverObjetoPlayModeWindow>("L9MoverObjetoPlayMode");w.minSize=new Vector2(405,525);}
 public static void SelectInHierarchy(){
  var go=Selection.activeGameObject;if(!go||!go.scene.IsValid())return;
  EditorApplication.ExecuteMenuItem("Window/General/Hierarchy");
  var type=typeof(EditorWindow).Assembly.GetType("UnityEditor.SceneHierarchyWindow");
  if(type!=null){
   var window=Resources.FindObjectsOfTypeAll(type).OfType<EditorWindow>().FirstOrDefault(w=>w==EditorWindow.focusedWindow)??Resources.FindObjectsOfTypeAll(type).OfType<EditorWindow>().FirstOrDefault();
   if(!window)window=EditorWindow.GetWindow(type);
   window.Show();window.Focus();Selection.activeGameObject=go;
   EditorGUIUtility.PingObject(go);
   try{var frame=type.GetMethod("FrameObject",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic,null,new[]{typeof(int),typeof(bool)},null);if(frame!=null)frame.Invoke(window,new object[]{go.GetInstanceID(),true});else window.SendEvent(new Event{type=EventType.KeyDown,keyCode=KeyCode.F});}catch(Exception ex){Debug.LogWarning("[L9Mover] Hierarchy: "+ex.Message);}
   window.Repaint();
  }else{Selection.activeGameObject=go;EditorGUIUtility.PingObject(go);}
 }
 static void SelectAnchor(Transform target){
  var en=L9MoverObjetoPlayMode.Resolve(target);if(en==null)return;
  L9MoverObjetoPlayMode.PrepareLinked(target,en);Selection.activeGameObject=target.gameObject;SelectInHierarchy();
 }
 static void ShowAnchorMenu(Transform[] candidates){
  if(candidates.Length==0){EditorUtility.DisplayDialog("L9Mover","No se encontró un anclaje activo persistente. Selecciona el anclaje original en la jerarquía.","Aceptar");return;}
  var menu=new GenericMenu();foreach(var a in candidates){var target=a;var en=L9MoverObjetoPlayMode.Resolve(target);if(en!=null)menu.AddItem(new GUIContent(en.originalName+" | "+en.path.Replace("/"," > ")),false,()=>SelectAnchor(target));}menu.ShowAsContext();
 }
 void OnSelectionChange(){Repaint();}void OnInspectorUpdate(){Repaint();}
 void OnGUI(){
  EditorGUILayout.LabelField("L9MoverObjetoPlayMode",EditorStyles.boldLabel);
  EditorGUILayout.HelpBox("Mueve y gira objetos durante Play Mode. Al salir, conserva solo los cambios capturados. Las poses de animación no se guardan automáticamente.",MessageType.Info);
  var t=Selection.activeTransform;EditorGUILayout.LabelField("Modo",EditorApplication.isPlaying?"PLAY MODE":"EDIT MODE");EditorGUILayout.LabelField("Seleccionado",t?t.name:"Ninguno");EditorGUILayout.LabelField("Pendientes / seguimiento",L9MoverObjetoPlayMode.Pending+" / "+L9MoverObjetoPlayMode.Tracked);
  using(new EditorGUI.DisabledScope(!t||!t.gameObject.scene.IsValid())){if(GUILayout.Button("Seleccionar en jerarquía"))SelectInHierarchy();}
  if(EditorApplication.isPlaying&&t){
   if(GUILayout.Button("Seleccionar anclaje correcto automáticamente")){
    var best=L9MoverObjetoPlayMode.BestAnchor(t,out var candidates);
    if(best){SelectAnchor(best);Debug.Log("[L9Mover] Anclaje automático: "+best.name);}
    else ShowAnchorMenu(candidates);
   }
   if(GUILayout.Button("Elegir anclaje manualmente"))ShowAnchorMenu(L9MoverObjetoPlayMode.Sources(t).ToArray());
  }
  if(!EditorApplication.isPlaying){EditorGUILayout.HelpBox("Guarda la escena antes de entrar en Play Mode. Selecciona un objeto que ya exista en ella.",MessageType.None);if(L9MoverObjetoPlayMode.Pending>0&&GUILayout.Button("Reintentar aplicar cambios pendientes"))L9MoverObjetoPlayMode.Restore();}
  else if(t){var e=L9MoverObjetoPlayMode.Resolve(t);if(e==null)EditorGUILayout.HelpBox("No se puede identificar un original inequívoco. Los objetos generados, renombrados o reparentados en Play Mode no se guardan automáticamente.",MessageType.Warning);
   else{
    L9MoverObjetoPlayMode.PrepareLinked(t,e); if(L9MoverObjetoPlayMode.IsLinked(t,e))EditorGUILayout.HelpBox("Anclaje reubicado por VRCFury: se guardara el desplazamiento relativo al original.",MessageType.Info);
    var rel=EditorGUILayout.ToggleLeft("Conservar ajuste relativo al avatar al reactivar (solo preview)",e.relativeEnabled);if(rel!=e.relativeEnabled)L9MoverObjetoPlayMode.SetRelative(t,rel);if(e.relativeCaptured)EditorGUILayout.HelpBox("Ajuste relativo a "+Uri.UnescapeDataString(e.referencePath)+". Se conserva en el mismo estado de constraints. No modifica las animaciones de VRChat.",MessageType.Info);
    var hold=EditorGUILayout.ToggleLeft("Mantener ajuste guardado al reactivar (Play Mode)",e.hold);if(hold!=e.hold)L9MoverObjetoPlayMode.SetHold(t,hold);
    var tracked=EditorGUILayout.ToggleLeft("Guardar mis movimientos W/E/R e Inspector automáticamente",e.tracked);if(tracked!=e.tracked)L9MoverObjetoPlayMode.Track(t,tracked);
    world=EditorGUILayout.ToggleLeft("Editar en coordenadas globales (se guarda el transform local)",world);
    EditorGUI.BeginChangeCheck();var p=EditorGUILayout.Vector3Field("Posición",world?t.position:t.localPosition);if(EditorGUI.EndChangeCheck()&&L9MoverObjetoPlayMode.Valid(p)){Undo.RecordObject(t,"L9Mover posición");if(world)t.position=p;else t.localPosition=p;L9MoverObjetoPlayMode.Capture(t,true,false);}
    EditorGUI.BeginChangeCheck();var r=EditorGUILayout.Vector3Field("Rotación",world?t.eulerAngles:t.localEulerAngles);if(EditorGUI.EndChangeCheck()&&L9MoverObjetoPlayMode.Valid(r)){Undo.RecordObject(t,"L9Mover rotación");if(world)t.rotation=Quaternion.Euler(r);else t.localRotation=Quaternion.Euler(r);L9MoverObjetoPlayMode.Capture(t,false,true);}
    EditorGUILayout.BeginHorizontal();if(GUILayout.Button("Guardar posición"))L9MoverObjetoPlayMode.Capture(t,true,false);if(GUILayout.Button("Guardar rotación"))L9MoverObjetoPlayMode.Capture(t,false,true);EditorGUILayout.EndHorizontal();
    EditorGUI.BeginChangeCheck();var scale=EditorGUILayout.Vector3Field("Escala local",t.localScale);if(EditorGUI.EndChangeCheck()&&L9MoverObjetoPlayMode.Valid(scale)){Undo.RecordObject(t,"L9Mover escala");t.localScale=scale;L9MoverObjetoPlayMode.Capture(t,false,false,true);} if(GUILayout.Button("Guardar escala"))L9MoverObjetoPlayMode.Capture(t,false,false,true);if(GUILayout.Button("Guardar posición + rotación + escala"))L9MoverObjetoPlayMode.Capture(t,true,true,true);
    EditorGUILayout.LabelField("Capturado",(e.savePosition?"Posición ":"")+(e.saveRotation?"Rotación ":"")+(e.saveScale?"Escala":""));if(GUILayout.Button("Descartar este objeto"))L9MoverObjetoPlayMode.Discard(t);
    EditorGUILayout.HelpBox("Mantener ajuste protege los transforms capturados en esta sesion. Para VRChat, ajusta el anclaje si el padre o un clip controla la posicion.",MessageType.None);
   }}
  if(L9MoverObjetoPlayMode.Pending>0&&GUILayout.Button("Descartar todos los cambios pendientes")&&EditorUtility.DisplayDialog("L9Mover","¿Descartar todos los cambios?","Descartar","Cancelar"))L9MoverObjetoPlayMode.DiscardAll();
  EditorGUILayout.HelpBox(L9MoverObjetoPlayMode.Status,MessageType.None);
 }
}
#endif