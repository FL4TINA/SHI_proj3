// 배치 규칙 6가지. 팀의 policy.py / sim.py와 같은 순서로 비교한다. 길이는 cm, 시간은 초.
const PAINT=[164,389],PREERECT=[-178,231],DEPTH=2500;
const dist=(p,q)=>Math.abs(p[0]-q[0])+Math.abs(p[1]-q[1]);
const less=(a,b)=>{for(let i=0;i<a.length;i++){if(Math.abs(a[i]-b[i])>1e-7)return a[i]<b[i]}return false};
const cellOf=y=>y==='W'||y==='E1'?1500:2100;
function route(z,uc){const wide=cellOf(z.yard)===2100,lane=wide?22:15,port=[z.x+uc/100,z.lane];let g=z.gates[0];for(const c of z.gates)if(Math.abs(port[0]-c[0])<Math.abs(port[0]-g[0]))g=c;return{lane,in:dist(PAINT,[g[1],g[2]])+dist(port,[g[1],g[2]]),out:dist([g[3],g[4]],PREERECT)+dist(port,[g[3],g[4]])}}
function yardOrder(zones){const o={};for(const z of zones)for(const g of z.gates){const v=dist(PAINT,[g[1],g[2]])+dist([g[3],g[4]],PREERECT);o[z.yard]=Math.min(o[z.yard]??1e9,v)}return o}
function segments(x,edge,spans){let a=x;const f=[];for(const[l,r]of spans.slice().sort((p,q)=>p[0]-q[0]||p[1]-q[1])){if(r<=a||l>=edge)continue;if(a<l)f.push([a,l]);a=Math.max(a,r)}if(a<edge)f.push([a,edge]);return f}
// b:{L,B,due} m·초, state[i]: 구역별 [{u,v,w,h,slot,due}], opt.limit(i): 볼 수 있는 [왼쪽,오른쪽] cm
function choose(method,b,state,zones,now,opt={}){
 const L=Math.round(b.L*100)+100,W=Math.round(b.B*100)+100,slotMode=method.startsWith('slot'),order=opt.order||yardOrder(zones);let best=null,key=null;
 const allowed=b.B>14?['E2','T']:['W','E1','E2','T'];
 const take=(k,c)=>{if(!key||less(k,key)){key=k;best=c}};
 zones.forEach((z,i)=>{
  if(!allowed.includes(z.yard)||(z.yard==='T'&&best)||(opt.only&&!opt.only.includes(i)))return;
  const s=cellOf(z.yard),width=z.n*s,A=state[i],[lo,hi]=opt.limit?opt.limit(i):[0,width],keep=+(z.yard==='E2'&&b.B<=14);
  const mk=(u,v,w,h,rot,slot)=>{const r=route(z,u+w/2);return{zone:i,yard:z.yard,u,v,w,h,rot,slot,in:r.in,out:r.out,lane:r.lane}};
  if(slotMode){if(W>s||L>DEPTH)return;for(let j=0;j<z.n;j++){const a=j*s;if(a<lo||a+s>hi)continue;if(A.some(q=>q.slot>=0?q.slot===j:q.u<a+s&&q.u+q.w>a))continue;const c=mk(a+(s-W)/2,(DEPTH-L)/2,W,L,0,j);
    take(method==='slot_near'?[c.in]:method==='slot_round'?[c.in+c.out]:method==='slot_due'?(b.due-now<=15*86400?[c.out,c.in]:[c.in,c.out]):[keep,c.in+c.out],c)}return}
  if(method==='area_corner'){for(let rot=0;rot<(b.L!==b.B?2:1);rot++){const[w,h]=rot?[L,W]:[W,L],X=[...new Set([lo,...A.map(q=>q.u+q.w)])].sort((p,q)=>p-q),V=[...new Set([0,...A.map(q=>q.v+q.h)])].sort((p,q)=>p-q);
    for(const x of X){if(x<lo||x+w>hi)continue;for(const v of V){if(v+h>DEPTH||A.some(q=>x<q.u+q.w&&x+w>q.u&&v<q.v+q.h&&v+h>q.v))continue;take([order[z.yard],rot,v,z.x*100+x],mk(x,v,w,h,rot,-1))}}}return}
  for(const[rot,[w,h]]of(L!==W?[[0,[W,L]],[1,[L,W]]]:[[0,[W,L]]]))for(const v of[...new Set([0,...A.map(q=>q.v+q.h)])].sort((p,q)=>p-q)){if(v+h>DEPTH)continue;
   for(const[l,r]of segments(lo,hi,A.filter(q=>v<q.v+q.h&&v+h>q.v).map(q=>[q.u,q.u+q.w]))){if(r-l<w)continue;const xs=new Set([l,r-w]);for(const q of A)for(const e of[q.u,q.u+q.w,q.u-w,q.u+q.w-w])if(l<=e&&e<=r-w)xs.add(e);
    for(const u of[...xs].sort((p,q)=>p-q)){const o=A.filter(q=>q.u<u+w&&u<q.u+q.w),inWay=o.filter(q=>q.v>=v+h).length,outWay=o.filter(q=>q.v+q.h<=v&&q.due<b.due).length,fresh=segments(u,u+w,o.map(q=>[q.u,q.u+q.w])).reduce((t,g)=>t+g[1]-g[0],0),c=mk(u,v,w,h,rot,-1),hand=Math.ceil(16/.17+(25-(v+h/2)/100+c.lane/2)/.45),work=.9*(c.in+c.out)+2*hand,late=Math.max(0,now+work+69-b.due);
     take([late,inWay+outWay,inWay,keep,fresh,v,work,c.out,i,u,v,rot],c)}}}
 });return best}

export{choose,yardOrder,cellOf,DEPTH};
