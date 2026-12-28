// Pure C# reference implementation. Distances are supplied by the scene.
// Local coordinates are integer centimetres, including the 50 cm safety border.
using System;
using System.Collections.Generic;
namespace Shipyard.V05 {
 public static class YardPlacementV05 {
  public sealed class Strip {
   public string Yard;
   public int Id, Cells;
   public double YardRoundM, LeftM;
   public List<Box> Active = new List<Box>();
   public int CellCm {get {return Yard=="W"||Yard=="E1"?1500:2100;}}
  }
  public sealed class Box {
   public int X,Y,W,H,Rot,Slot=-1;
   public double Due;
   public Strip Row;
   public int Right { get {return X+W;} }
   public int Top { get {return Y+H;} }
  }
  public delegate void Route(Strip row,double centerUM,out double inM,out double outM);
  static bool Earlier(double[] k,double[] best) {
   if(best==null)return true;
   for(int i=0;i<k.Length;i++)if(k[i]!=best[i])return k[i]<best[i];
   return false;
  }
  static IEnumerable<Box> Options(Strip r,int w,int h,bool slot,int rot) {
   if(h>2500||w>r.Cells*r.CellCm)yield break;
   if(slot) {
    if(w>r.CellCm)yield break;
    for(int j=0;j<r.Cells;j++){
     bool busy=false;
     foreach(Box a in r.Active)if(a.Slot==j)busy=true;
     if(!busy)yield return new Box{Row=r,X=j*r.CellCm+(r.CellCm-w)/2,Y=(2500-h)/2,W=w,H=h,Slot=j};
    }
    yield break;
   }
   int end=r.Cells*r.CellCm-w;
   var xs=new SortedSet<int>{0,end};
   var ys=new SortedSet<int>{0};
   foreach(Box a in r.Active){
    xs.Add(a.X);xs.Add(a.Right);xs.Add(a.X-w);xs.Add(a.Right-w);ys.Add(a.Top);
   }
   foreach(int y in ys)foreach(int x in xs) {
    if(y+h>2500||x<0||x>end)continue;
    bool busy=false;
    foreach(Box a in r.Active)if(x<a.Right&&x+w>a.X&&y<a.Top&&y+h>a.Y){busy=true;break;}
    if(!busy)yield return new Box{Row=r,X=x,Y=y,W=w,H=h,Rot=rot};
   }
  }
  // No state mutation. Reserve the winning box atomically before the next request.
  public static Box Choose(string method,int lengthCm,int breadthCm,double dueS,double nowS,
      string allowedYards,IList<Strip> rows,Route route) {
   bool slot=method.StartsWith("slot_",StringComparison.Ordinal);
   string[] known={"slot_near","slot_round","slot_due","slot_proposed","area_corner","area_proposed"};
   if(Array.IndexOf(known,method)<0||lengthCm<=0||breadthCm<=0)throw new ArgumentException("method or size");
   int w=breadthCm+100,h=lengthCm+100;
   double[] best=null; Box winner=null;
   var allowed=new HashSet<string>(allowedYards.Split('|'));
   for(int pass=0;pass<2;pass++){
    foreach(Strip r in rows) {
     if((r.Yard=="T")!=(pass==1)||!allowed.Contains(r.Yard))continue;
     if(breadthCm>1400&&r.Yard!="E2"&&r.Yard!="T")continue;
     int keep=r.Yard=="E2"&&breadthCm<=1400?1:0;
     for(int rot=0;rot<(!slot&&w!=h?2:1);rot++)
     foreach(Box b in Options(r,rot==0?w:h,rot==0?h:w,slot,rot)) {
      b.Due=dueS;
      double di,dout; route(r,(b.X+b.W*.5)/100.0,out di,out dout);
      if(!(di>=0&&dout>=0)||double.IsInfinity(di+dout))throw new ArgumentException("route");
      double[] k;
      switch(method) {
       case "slot_near":k=new double[]{di,r.Id,b.Slot};break;
       case "slot_round":k=new double[]{di+dout,r.Id,b.Slot};break;
       case "slot_due":k=dueS-nowS<=15*86400?new double[]{dout,di,r.Id,b.Slot}:new double[]{di,dout,r.Id,b.Slot};break;
       case "slot_proposed":k=new double[]{keep,di+dout,r.Id,b.Slot};break;
       case "area_corner":k=new double[]{r.YardRoundM,rot,b.Y,r.LeftM+b.X/100.0,r.Id};break;
       default:
        int front=0,earlier=0,fresh=b.W,cursor=b.X;
        var overlap=r.Active.FindAll(a=>b.X<a.Right&&b.Right>a.X);
        overlap.Sort((a,z)=>a.X.CompareTo(z.X));
        foreach(Box a in overlap){
         if(a.Y>=b.Top)front++;
         if(a.Top<=b.Y&&a.Due<dueS)earlier++;
         fresh-=Math.Max(0,Math.Min(b.Right,a.Right)-Math.Max(cursor,a.X));
         cursor=Math.Max(cursor,a.Right);
        }
        double lane=r.CellCm==1500?15:22;
        double handle=Math.Ceiling(16/.17+(25-(b.Y+b.H*.5)/100.0+lane/2)/.45);
        double work=.9*(di+dout)+2*handle;
        double late=Math.Max(0,nowS+work+69-dueS);
        k=new double[]{late,front+earlier,front,keep,fresh,b.Y,work,dout,r.Id,b.X,b.Y,rot};
        break;
      }
      if(Earlier(k,best)){best=k;winner=b;}
     }
    }
    if(winner!=null)return winner;
   }
   return null;
  }
 }
}
