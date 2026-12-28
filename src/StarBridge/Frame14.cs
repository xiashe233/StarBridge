using System;
using System.Linq;
using System.Numerics;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
namespace StarBridge;
// Collecting an item can go straight to its photo, with the frame already on that part of the body.
public sealed partial class Plugin {
 IGameGui gameGui;
 string askShot="";
 // Which bones a part covers, and the room to leave around them: sides, top, bottom.
 // The room is a share of the character's height on screen, so it fits every race and distance.
 static readonly Dictionary<byte,(string[] bones,float side,float top,float bottom)> bodyParts=new(){
  {3,(new[]{"j_kao"},.13f,.19f,.05f)},
  {4,(new[]{"j_kubi","j_kosi","j_ude_a_l","j_ude_a_r","j_ude_b_l","j_ude_b_r"},.07f,.03f,.13f)},
  {5,(new[]{"j_ude_b_l","j_ude_b_r","j_te_l","j_te_r"},.08f,.05f,.10f)},
  {7,(new[]{"j_kosi","j_asi_a_l","j_asi_a_r","j_asi_b_l","j_asi_b_r","j_asi_d_l","j_asi_d_r"},.10f,.05f,.03f)},
  {8,(new[]{"j_asi_b_l","j_asi_b_r","j_asi_d_l","j_asi_d_r","j_asi_e_l","j_asi_e_r"},.07f,.02f,.05f)},
  {9,(new[]{"j_kao"},.10f,.13f,.04f)},
  {10,(new[]{"j_kubi","j_sebo_c"},.12f,.06f,.06f)},
  {11,(new[]{"j_ude_b_l","j_ude_b_r","j_te_l","j_te_r"},.07f,.04f,.08f)},
  {12,(new[]{"j_te_r"},.07f,.07f,.08f)},
  {13,(new[]{"j_te_l"},.07f,.07f,.08f)}
 };
 nint boneOwner;
 int boneCount;
 readonly Dictionary<string,int> boneIndex=new();
 // Where the wanted bones are right now. Only reads what the game has already worked out for this frame.
 unsafe bool Bones(string[] names,List<Vector3> spots,out Vector3 feet,out float tall){
  feet=default;tall=0;
  var control=Control.Instance();var self=control==null?null:control->LocalPlayer;
  if(self==null)return false;
  var body=self->DrawObject;
  if(body==null||body->GetObjectType()!=ObjectType.CharacterBase)return false;
  var frame=((CharacterBase*)body)->Skeleton;
  if(frame==null||frame->PartialSkeletonCount==0||frame->PartialSkeletons==null)return false;
  var pose=frame->PartialSkeletons[0].GetHavokPose(0);
  if(pose==null||pose->Skeleton==null||pose->ModelInSync==0)return false;
  var bones=pose->Skeleton->Bones;var spot=pose->ModelPose;
  if(bones.Data==null||spot.Data==null||bones.Length<=0||bones.Length>2048||spot.Length<bones.Length)return false;
  if(boneOwner!=(nint)pose->Skeleton||boneCount!=bones.Length){
   boneIndex.Clear();
   for(int i=0;i<bones.Length;i++){
    string name=bones.Data[i].Name.String;
    if(!string.IsNullOrEmpty(name))boneIndex.TryAdd(name,i);
   }
   boneOwner=(nint)pose->Skeleton;boneCount=bones.Length;
  }
  var place=frame->Transform;
  var turn=new Quaternion(place.Rotation.X,place.Rotation.Y,place.Rotation.Z,place.Rotation.W);
  var size=new Vector3(place.Scale.X,place.Scale.Y,place.Scale.Z);feet=new Vector3(place.Position.X,place.Position.Y,place.Position.Z);
  var origin=feet;
  Vector3 World(int i){var t=spot.Data[i].Translation;return origin+Vector3.Transform(new Vector3(t.X,t.Y,t.Z)*size,turn);}
  foreach(var name in names)if(boneIndex.TryGetValue(name,out int i))spots.Add(World(i));
  if(spots.Count==0||!boneIndex.TryGetValue("j_kao",out int head))return false;
  tall=Vector3.Distance(World(head),feet);
  return float.IsFinite(tall)&&tall is >.2f and <12f&&spots.All(s=>float.IsFinite(s.X+s.Y+s.Z)&&Vector3.Distance(s,origin)<15f);
 }
 // Grows a box around its middle until it has the wanted shape, and keeps it on the screen.
 static (Vector2 a,Vector2 b) Grow(Vector2 a,Vector2 b,float ratio,Vector2 screen){
  var size=b-a;var middle=(a+b)/2;
  if(size.X<size.Y*ratio)size.X=size.Y*ratio;else size.Y=size.X/ratio;
  size*=Math.Min(1,Math.Min(screen.X/size.X,screen.Y/size.Y));
  a=Vector2.Clamp(middle-size/2,Vector2.Zero,screen-size);
  return (a,a+size);
 }
 static bool PartBox(IReadOnlyList<Vector2> points,float high,(string[] bones,float side,float top,float bottom) part,float ratio,Vector2 screen,out Vector2 a,out Vector2 b){
  a=b=default;
  if(points.Count==0||!float.IsFinite(high)||high<40)return false;
  a=points.Aggregate(Vector2.Min)-Pt(part.side,part.top)*high;b=points.Aggregate(Vector2.Max)+Pt(part.side,part.bottom)*high;
  // Mostly outside the picture: there is nothing sensible to frame.
  var middle=(a+b)/2;
  if(!float.IsFinite(a.X+a.Y+b.X+b.Y)||middle.X<0||middle.Y<0||middle.X>screen.X||middle.Y>screen.Y)return false;
  a=Vector2.Clamp(a,Vector2.Zero,screen);b=Vector2.Clamp(b,Vector2.Zero,screen);
  if(b.X-a.X<24||b.Y-a.Y<24)return false;
  (a,b)=Grow(a,b,ratio,screen);return true;
 }
 bool frameFault;
 // Keeps the frame on the item while the camera or the character moves, until the player takes over.
 void FollowPart(Shot s,Vector2 origin,Vector2 screen){
  if(!s.Auto||frameFault||gameGui==null||Loading14||!bodyParts.TryGetValue(s.Slot,out var part))return;
  try{
   var spots=new List<Vector3>();
   if(!Bones(part.bones,spots,out var feet,out float tall))return;
   var points=new List<Vector2>();
   foreach(var spot in spots)if(gameGui.WorldToScreen(spot,out var at))points.Add(at-origin);
   if(points.Count<spots.Count)return;
   if(!gameGui.WorldToScreen(feet,out var low)||!gameGui.WorldToScreen(feet+new Vector3(0,tall,0),out var top))return;
   if(!PartBox(points,Vector2.Distance(low,top),part,cfg.ShotRatio==0?.85f:shotRatios[Math.Clamp(cfg.ShotRatio,0,2)],screen,out var a,out var b))return;
   a/=screen;b/=screen;
   // Breathing should not make the frame tremble.
   if(s.Aimed&&Vector2.Distance(a,s.From)+Vector2.Distance(b,s.To)<.006f)return;
   float step=s.Aimed?.25f:1;s.Aimed=true;
   s.From=Vector2.Lerp(s.From,a,step);s.To=Vector2.Lerp(s.To,b,step);
  }catch(Exception e){frameFault=true;s.Auto=false;log.Error(e,"自动对准部位");}
 }
 bool Loading14=>condition13!=null&&(condition13[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas]||condition13[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas51]);
 // ---- right after collecting ----
 void AfterPick(string id){
  if(!cfg.PickShotAsked){askShot=id;return;}
  if(cfg.PickShot)AutoShoot(id);
 }
 void AutoShoot(string id){
  var p=cfg.Picks.FirstOrDefault(x=>x.Id==id);if(p==null)return;
  try{
   if(Busy){message="已收进精选。现在有任务在跑，照片稍后在精选里拍";return;}
   if(!Effective(CharacterCollection(),p.Mod).On){message="已收进精选。模组没开启，拍出来是原版衣服，开启后再到精选里拍";return;}
   BeginPickPhoto(id);
   if(cfg.PickDye&&!p.Dye)try{SetPick(WithDye(p));}catch(Exception e){log.Debug(e,"记录染色");}
  }catch(Exception e){message="已收进精选，照片没拍成  "+e.Message;}
 }
 void SetAutoShot(bool on){cfg.PickShot=on;cfg.PickShotAsked=true;Save();}
 void ShotAskWindow(){
  var view=ImGui.GetMainViewport();bool open=true;string id=askShot;
  ImGui.SetNextWindowPos(view.WorkPos+view.WorkSize/2,ImGuiCond.Appearing,Pt(.5f,.5f));
  ImGui.SetNextWindowSize(Pt(450*u,0),ImGuiCond.Always);
  ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding,Pt(20*u,17*u));
  bool visible=ImGui.Begin("收藏时自动拍照？###star14Shot",ref open,ImGuiWindowFlags.AlwaysAutoResize|ImGuiWindowFlags.NoCollapse|ImGuiWindowFlags.NoSavedSettings);
  try{
   if(!visible)return;
   Wrap("开启后，每次点星星收藏单件，都会自动穿上它并打开拍照，取景框直接对准那个部位。以后一眼就能看出是哪件衣服。");
   Hint("只换外观，不会开关模组。随时可以在「试穿与快捷键」里改。");
   Gap(3*u);
   if(Primary("开启，现在就拍")){askShot="";SetAutoShot(true);AutoShoot(id);}
   Same();if(B("先不用")){askShot="";SetAutoShot(false);}
  }finally{ImGui.End();ImGui.PopStyleVar();if(!open)askShot="";}
 }
}
