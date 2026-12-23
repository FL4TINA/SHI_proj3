// 실행: node src/lib/placementRules.check.mjs — 팀 Python 결과와 자리가 같은지 확인
import{readFileSync}from'node:fs';
const src=readFileSync(new URL('./placementRules.js',import.meta.url),'utf8');
const{choose,yardOrder}=await import('data:text/javascript,'+encodeURIComponent(src));
const D=JSON.parse(readFileSync(new URL('../data/placements.json',import.meta.url)));const order=yardOrder(D.zones);let same=0,all=0;
for(const m in D.runs){let act=D.zones.map(()=>[]);for(const r of D.runs[m]){const[i,z,u,v,w,h,slot,t,take]=r,b=D.blocks[i];act=act.map(a=>a.filter(q=>q.take>t));const c=choose(m,{L:b[1],B:b[2],due:b[3]},act,D.zones,t,{order});all++;if(c&&c.zone===z&&Math.abs(c.u-u)<1.1&&Math.abs(c.v-v)<1.1)same++;act[z].push({u,v,w,h,slot,due:b[3],take})}}
console.log(`${same}/${all} 일치`);process.exit(same>=13199?0:1);
