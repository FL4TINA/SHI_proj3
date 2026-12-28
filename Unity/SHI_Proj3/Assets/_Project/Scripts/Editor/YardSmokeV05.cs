#if UNITY_EDITOR
using static Shipyard.V05.YardPlacementV05;
using UnityEditor;
using System;
public static class YardSmokeV05 {
 static void Flat(Strip s,double u,out double a,out double b){a=100;b=100;}
 static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
 [MenuItem("Tools/Shipyard/Check placement v05")]
 static void Run(){
  var west=new Strip{Yard="W",Id=0,Cells=2};
  var east=new Strip{Yard="E2",Id=1,Cells=1};
  var temp=new Strip{Yard="T",Id=2,Cells=1};
  var rows=new[]{temp,east,west};
  foreach(string m in new[]{"slot_near","slot_round","slot_due","slot_proposed","area_corner","area_proposed"}){
   var p=Choose(m,2000,1500,90000,0,"E2|T",rows,Flat);
   Check(p!=null&&p.Row==east,"regular first "+m);
   east.Active.Add(p);
   var q=Choose(m,2000,1500,90000,0,"E2|T",rows,Flat);
   Check(q!=null&&q.Row==temp,"temporary "+m);
   temp.Active.Add(q);
   Check(Choose(m,2000,1500,90000,0,"E2|T",rows,Flat)==null,"full "+m);
   east.Active.Clear();temp.Active.Clear();
  }
  west.Active.Add(new Box{Row=west,X=0,Y=0,W=1000,H=1000,Due=90000});
  var before=Choose("area_proposed",900,900,80000,0,"W|E2|T",rows,Flat);
  var after=Choose("area_proposed",900,900,100000,0,"W|E2|T",rows,Flat);
  Check(before.Row==west&&before.X==0&&before.Y==1000,"early goes in front");
  Check(after.Row==west&&after.X==1000&&after.Y==0,"late goes beside");
  UnityEngine.Debug.Log("Yard v0.5 placement smoke PASS");
 }
}
#endif
