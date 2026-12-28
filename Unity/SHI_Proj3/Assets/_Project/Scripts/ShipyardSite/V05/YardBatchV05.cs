using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace Shipyard.V05 {
 // Call from the simulation main thread. A single player handles ONE row.
 public static class YardBatchV05 {
  [Serializable] public sealed class Job {
   public string condition, method, input;
   public int margin_s, stop_start_s, stop_end_s;
  }
  [Serializable] public sealed class Result {
   public string status, detail, truck_id, block_id, resource, waiting_for;
   public double sim_s, wait_s;
   public int completed_count;
  }
  public static string Folder {get; private set;}
  public static Job Current {get; private set;}
  public static bool Finished {get; private set;}
  static float nextPulse;
  public static bool Begin() {
   var args=Environment.GetCommandLineArgs();
   int i=Array.IndexOf(args,"-yardRun");
   if(i<0)return false;
   if(Current!=null)throw new InvalidOperationException("One row per player");
   Folder=Path.GetFullPath(args[i+1]);
   Current=JsonUtility.FromJson<Job>(File.ReadAllText(Path.Combine(Folder,"job.json")));
   if(Current==null || Current.margin_s!=7200)throw new InvalidDataException("job.json");
   Application.runInBackground=true;
   Pulse();
   return true;
  }
  // Call even during weather stops and during normal queue waits.
  public static void Pulse(){
   if(Current==null||Finished||Time.realtimeSinceStartup<nextPulse)return;
   File.WriteAllText(Path.Combine(Folder,"heartbeat"),"alive");
   nextPulse=Time.realtimeSinceStartup+2f;
  }
  public static void Deadlock(double simS,int done,string truck,string block,string resource,
                               string waitingFor,double waitS,string detail){
   Close(new Result{status="DEADLOCK",sim_s=simS,completed_count=done,truck_id=truck,
    block_id=block,resource=resource,waiting_for=waitingFor,wait_s=waitS,detail=detail});
  }
  public static void Complete(double simS,int done){
   Close(new Result{status=done==2200?"COMPLETE":"FAILED",sim_s=simS,completed_count=done,detail="end"});
  }
  static void Close(Result result){
   if(Current==null||Finished)return;
   Finished=true;
   try {
    string dest=Path.Combine(Folder,"result.json");
    File.WriteAllText(dest+".tmp",JsonUtility.ToJson(result,true),new UTF8Encoding(false));
    File.Move(dest+".tmp",dest);
   } finally {
    Application.Quit(result.status=="COMPLETE"?0:result.status=="DEADLOCK"?20:21);
   }
  }
 }
}
