'use strict';
const $=s=>document.querySelector(s),web=window.chrome.webview,test=location.search.includes('test=1');
const icons={
 grid:'M3 3h7v7H3zM14 3h7v7h-7zM3 14h7v7H3zM14 14h7v7h-7z',
 film:'M3 4h18v16H3zM7 4v16M17 4v16M3 9h4M3 15h4M17 9h4M17 15h4',
 actors:'M14 8a4 4 0 1 1-8 0 4 4 0 0 1 8 0zM2 21v-2q0-5 8-5t8 5v2M18 5q5 3 0 6M19 15q3 1 3 5',
 star:'M12 2l3 7 7 .6-5.4 5L18 22l-6-3.7L6 22l1.4-7.4L2 9.6 9 9Z',
 heart:'M12 21S2 14 2 8a5.4 5.4 0 0 1 10-2.2A5.4 5.4 0 0 1 22 8c0 6-10 13-10 13Z',
 bolt:'M14 2L4 14h7l-1 8 10-12h-7z',
 folder:'M2 5q0-1 1-1h7l3 3h8q1 0 1 1v11q0 1-1 1H3q-1 0-1-1Z',
 history:'M3 11a9 9 0 1 1 2 7M3 5v6h6M12 7v5l3 2',
 help:'M22 12A10 10 0 1 1 2 12a10 10 0 1 1 20 0M9 9a3 3 0 1 1 5 2c-1.8 1-2 1.5-2 3M12 17h.01',
 check:'M21 12a9 9 0 1 1-9-9M8 11l4 4 10-11',
 settings:'M3 6h5m4 0h9M3 12h12m4 0h2M3 18h3m4 0h11M12 6a2 2 0 1 1-4 0 2 2 0 1 1 4 0M19 12a2 2 0 1 1-4 0 2 2 0 1 1 4 0M10 18a2 2 0 1 1-4 0 2 2 0 1 1 4 0',
 search:'M17 10a7 7 0 1 1-14 0 7 7 0 1 1 14 0M16 16l5 5',
 back:'M19 12H5m7-7-7 7 7 7',
 sync:'M3 10a9 9 0 0 1 16-4l2 3m0-5v5h-5M21 14a9 9 0 0 1-16 4l-2-3m0 5v-5h5',
 eye:'M2 12q10-15 20 0-10 15-20 0M15 12a3 3 0 1 1-6 0 3 3 0 1 1 6 0',
 hide:'M3 3l18 18M2 12q4-6 6-5M22 12Q17 5 13 5M2 12q6 9 14 6M19 15l3-3',
 layout:'M3 5h18v14H3zM9 5v14',
 dice:'M3 6h4q2 0 5 6t5 6h4m-3-3 3 3-3 3M3 18h4q1 0 3-3M14 9q1-3 3-3h4m-3-3 3 3-3 3',
 play:'M7 4l13 8-13 8z',filter:'M3 5h18l-7 8v6l-4 2v-8Z',close:'M6 6l12 12M18 6L6 18'
};
const ic=k=>'<svg class="ico" viewBox="0 0 24 24"><path d="'+icons[k]+'"/></svg>';
const e=v=>String(v??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
const post=(op,key='',value='',more={})=>web.postMessage({op,key,value,...more});
const fmt=n=>n.toLocaleString('en-US'),gb=n=>n<1073741824?(n/1048576).toFixed(0)+' MiB':(n/1073741824).toFixed(2)+' GiB';
const clean=s=>s.toLowerCase().normalize('NFKC').replace(/[\s._-]+/g,'').replace(/([a-z])0+(\d)/g,'$1$2');
const unique=a=>[...new Set(a.filter(Boolean))],byName=(a,b)=>a.localeCompare(b,'zh-CN'),last=m=>m.progress?.at||0;
const clock=d=>[Math.floor(d/3600),Math.floor(d%3600/60),Math.floor(d%60)].map(v=>String(v).padStart(2,'0')).join(':');
let list=[],users={},settings={},historyMap={},state={},mode='wall',cacheVer=0,results=[],actors=[],dirs=[],selected='',back=[],filters={},people={},navCount={},timer;
const page=$('#page'),wall=$('#wall'),modal=$('#modal'),shade=$('#shade');
const sections=[['wall','电影墙','grid','COLLECTION'],['all','全部作品','film','ALL TITLES'],['actors','演员','actors','PEOPLE'],['ltx','LTX 专区','bolt','LTX EDITIONS'],['folders','云端目录','folder','CLOUD FOLDERS'],['fav','我的收藏','heart','FAVOURITES'],['watch','继续观看','history','RESUME'],['history','观看记录','check','RECENTLY PLAYED'],['unknown','未匹配','help','UNMATCHED']];
const choices={mark:'全部版本',year:'发行年份',studio:'全部厂商',status:'观看状态',folder:'所有目录',actor:'全部演员'};
const sorts={recent:'最近入库',date:'发行日期',name:'番号排序',size:'文件大小',history:'最近观看',shuffle:'随机排列'};
function opts(o){return Object.entries(o).map(([k,v])=>'<option value="'+e(k)+'">'+e(v)+'</option>').join('')}
function toast(s){clearTimeout(timer);$('#toast').hidden=false;$('#toast').textContent=s;timer=setTimeout(()=>$('#toast').hidden=true,3500)}
function save(){if(!test)post('settings','',JSON.stringify(settings))}
function fav(k){if(users[k])delete users[k];else users[k]=true;post('user','',JSON.stringify(users));if(mode=='fav')filter(false);else draw(true);nav()}
function reactionBadge(m){
 const value=state.reactions[m.key];
 return value===1?'<span class="pill liked">喜欢</span>':value===-1?'<span class="pill disliked">不喜欢</span>':''
}
function updateReaction({key,value}){
 if(value)state.reactions[key]=value;else delete state.reactions[key];
 if(selected===key&&$('#movieReaction'))$('#movieReaction').innerHTML=reactionBadge({key});
 if(['喜欢','不喜欢'].includes(filters.status))filter(false);else draw(true)
}
function title(m){return (settings.orig?m.meta?.title:m.meta?.zh)||m.meta?.title||m.files[0].name}
const fileOwner=new Map(), moviesByKey=new Map(), sorted=new Map();
function progress(m){return m.progress}
function setProgress(m){
 let newest;
 for(const f of m.files){
  const h=historyMap[f.id];
  if(h?.at&&(!newest||h.at>newest.at))newest={...h,fid:f.id}
 }
 m.progress=newest
}
function resetHistory(data){
 historyMap=data;sorted.delete('history');
 for(const m of list)setProgress(m);
 nav();filter(false)
}
function progressEntry({id,entry}){
 historyMap[id]=entry;
 const m=fileOwner.get(id);if(!m)return;
 const before=m.progress;setProgress(m);sorted.delete('history');
 const changed=!!before!==!!m.progress||!!partial(before)!==!!partial(m.progress);
 if(changed)nav();
 if($('#sort').value==='history'||(changed&&(['watch','history'].includes(mode)||['未观看','观看中','已看完'].includes(filters.status)))){
  filter(false);return
 }
 for(const tile of wall.children){
  if(results[tile.dataset.i]!==m)continue;
  let bar=tile.querySelector('.bar');
  if(!bar){bar=document.createElement('i');bar.className='bar';tile.querySelector('.art').append(bar)}
  tile.stamp=null;
  bar.style.width=Math.min(100,m.progress.time/m.progress.duration*100)+'%'
 }
}
function partial(h){return h&&h.time>2&&h.time<h.duration-5}
function play(m,fid='',resume=true){
 const h=progress(m);
 if(!fid&&resume&&partial(h))fid=h.fid;
 const f=m.files.find(x=>x.id==fid)||m.files[0];
 const j=historyMap[f.id];post('play',m.key,f.id,{seconds:resume&&partial(j)?j.time:0});
}
function prepare(m){
  moviesByKey.set(m.key,m);
  for(const f of m.files)fileOwner.set(f.id,m);
  setProgress(m);
  const t=m.meta,f=m.files;
  m.size=f.reduce((v,x)=>v+x.bytes,0);m.recent=f.map(x=>x.id).sort().at(-1);m.rand=Math.random();
  m.marks=unique(f.flatMap(x=>x.marks));if(/VR/i.test(m.code)&&!m.marks.includes('VR'))m.marks.push('VR');
  m.folders=unique(f.map(x=>x.path));m.cast=t?.cast||[];m.year=t?.date?.slice(0,4);
  m.search=null;
  m.tags=(t?.tags||[]).map(x=>x.trim());
}
function searchText(m){
 if(m.search!==null)return m.search;
 const t=m.meta,f=m.files;
 m.search=clean([m.code,t?.title,t?.zh,...f.map(x=>x.name),...m.folders,...m.cast,...m.aliases,...t?.actors||[],t?.studio,t?.label,t?.director,t?.series,...(t?.tags||[]).map(x=>Genres.searchText(x)),...m.marks].join(' '));
 return m.search
}
// Build text in idle slices. A query arriving earlier computes missing entries immediately.
let indexing;
function warmSearch(){
 if(indexing)cancelIdleCallback(indexing);
 let i=0;
 function step(deadline){
  while(i<list.length&&deadline.timeRemaining()>2)searchText(list[i++]);
  indexing=i<list.length?requestIdleCallback(step):0
 }
 indexing=requestIdleCallback(step)
}
function updateCard({movie,coverOnly}){
 const m=moviesByKey.get(movie.key);if(!m){post('init');return}
 const random=m.rand;
 m.imageVersion=(m.imageVersion||0)+1;
 if(coverOnly){
  const membership=!m.meta&&m.custom!==movie.custom;
  m.custom=movie.custom;
  if(membership){nav();if(mode==='wall')filter(false)}
  for(const tile of wall.children)if(results[tile.dataset.i]===m){
   tile.remove();range='';draw();break
  }
 }else{
  Object.assign(m,movie);prepare(m);m.rand=random;sorted.clear();rebuild()
 }
 if(selected===m.key&&!modal.hidden)details(m)
}
function enrich(data){
 state=data;list=data.list;settings=JSON.parse(data.settings);users=JSON.parse(data.user);historyMap=JSON.parse(data.history);cacheVer++;
 moviesByKey.clear();fileOwner.clear();sorted.clear();
 for(const m of list)prepare(m);
 applySettings();rebuild();warmSearch();
 if(selected&&modal.hidden==false){let m=list.find(x=>x.key===selected);if(m)details(m);else closeModal()}
 $('#libInfo').innerHTML='<span class="dot" '+(data.signed?'':'style="background:#8792a8"')+'></span>'+(data.signed?'115 · 已保存授权':'离线片库')+'<br>'+fmt(data.total)+' 个文件<br>'+e(data.date);
}
function rebuild(){
 const ar=new Map(),dr=new Map();
 for(const m of list){
  for(const [collection,keys] of [[ar,m.cast],[dr,m.folders]])for(const k of keys){if(!collection.has(k))collection.set(k,{name:k,search:clean(k),n:0,ltx:0});const row=collection.get(k);row.n++;if(m.marks.includes('LTX'))row.ltx++;}
 }
 const count=(a,b)=>b.n-a.n||byName(a.name,b.name);
 actors=[...ar.values()].sort(count);dirs=[...dr.values()].sort(count);
 nav();libraryGenres=Genres.catalogue(list);filtersReady=false;
 if(!$('#filters').hidden)buildFilters();
 filter(false)
}
function nav(){
 navCount={wall:list.filter(x=>x.meta||x.custom).length,all:list.length,ltx:list.filter(x=>x.marks.includes('LTX')).length,unknown:list.filter(m=>!m.meta).length,fav:list.filter(m=>users[m.key]).length,actors:actors.length,folders:dirs.length,watch:list.filter(m=>partial(progress(m))).length,history:list.filter(m=>last(m)).length};
 $('#nav').innerHTML=sections.map(([k,n,icon],i)=>(i==0?'<h5>我的片库</h5>':i==5?'<h5>个人空间</h5>':'')+'<button data-mode="'+k+'" class="'+(mode==k?'active':'')+'">'+ic(icon)+n+'<small>'+fmt(navCount[k])+'</small></button>').join('');
 $('#back').disabled=!back.length
}
function applySettings(){
 document.body.classList.toggle('private',!!settings.blur);$('#blur').innerHTML=ic(settings.blur?'hide':'eye');$('#size').value=settings.size||188;
}
function remember(){back.push({mode,filters:{...filters},query:search.value,y:page.scrollTop,sort:$('#sort').value});if(back.length>40)back.shift()}
function go(k,f={},push=true,query=''){
 if(!$('#wiki').hidden)window.leaveWiki();
 if(push)remember();closeModal();mode=k;filters=f;search.value=query;
 $('#sort').value=k=='history'||k=='watch'?'history':(settings.sort||'recent');
 $('#filters').hidden=true;$('#filter').classList.remove('open');nav();setFilters();filter();
}
function prev(){if(!modal.hidden)return closeModal();const p=back.pop();if(!p)return;go(p.mode,p.filters,false,p.query);$('#sort').value=p.sort;filter();page.scrollTop=p.y;draw(true)}
let filtersReady=false;
function buildFilters(){
 if(filtersReady)return;
 filtersReady=true;
 const options={mark:['LTX','4K','8K','60FPS','VR','UC','HDR','RESTORED','无码破解'],year:unique(list.map(x=>x.year)).sort().reverse(),studio:unique(list.map(x=>x.meta?.studio)).sort(byName),actor:actors.map(x=>x.name),folder:dirs.map(x=>x.name),status:['未观看','观看中','已看完','已收藏','喜欢','不喜欢','多文件','资料冲突']};
 $('#filters').innerHTML=Object.entries(choices).map(([key,n])=>'<select data-filter="'+key+'">'+opts({'':n})+options[key].map(x=>'<option value="'+e(x)+'">'+e(x)+'</option>').join('')+'</select>').join('')+'<button id="clear">清除条件</button>';
 $('#clear').onclick=()=>{filters={};setFilters();search.value='';filter()};setFilters()
}
function setFilters(){document.querySelectorAll('[data-filter]').forEach(x=>x.value=filters[x.dataset.filter]||'')}
function okay(m){
 if(mode=='wall'&&!m.meta&&!m.custom||mode=='ltx'&&!m.marks.includes('LTX')||mode=='unknown'&&m.meta||mode=='fav'&&!users[m.key]||mode=='watch'&&!partial(progress(m))||mode=='history'&&!last(m))return false;
 const f=filters;
 if(f.year&&m.year!=f.year||f.mark&&!m.marks.includes(f.mark)||f.actor&&!m.cast.includes(f.actor)||f.folder&&!m.folders.includes(f.folder)||f.studio&&m.meta?.studio!=f.studio||f.tag&&!f.tag.names[f.tag.join==='all'?'every':'some'](n=>m.tags.includes(n)))return false;
 return !f.status||({'未观看':!last(m),'观看中':!!partial(progress(m)),'已看完':!!last(m)&&!partial(progress(m)),'已收藏':!!users[m.key],'喜欢':state.reactions[m.key]===1,'不喜欢':state.reactions[m.key]===-1,'多文件':m.files.length>1,'资料冲突':m.candidates>1&&!m.meta})[f.status]
}
function filter(reset=true){
 const q=search.value.trim().split(/\s+/).map(clean).filter(Boolean),section=sections.find(x=>x[0]==mode),collections=mode=='actors'||mode=='folders';
 const sort=$('#sort').value;
 if(collections)results=(mode=='actors'?actors:dirs).filter(r=>q.every(t=>r.search.includes(t)));
 else{
  // All comparators are independent of the active filters. Stable order is preserved.
  const key=sort==='name'?sort+!!settings.orig:sort;
  if(!sorted.has(key))sorted.set(key,list.slice().sort(({recent:(a,b)=>b.recent.length-a.recent.length||b.recent.localeCompare(a.recent),date:(a,b)=>(b.meta?.date||'').localeCompare(a.meta?.date||''),size:(a,b)=>b.size-a.size,name:(a,b)=>byName(a.code||title(a),b.code||title(b)),history:(a,b)=>last(b)-last(a),shuffle:(a,b)=>a.rand-b.rand})[sort]));
  const order=sorted.get(key),matches=[];
  for(const m of order){
   if(!okay(m))continue;
   if(q.length){
    const text=searchText(m);
    if(!text.includes(q[0])||(q.length>1&&!q.every(t=>text.includes(t))))continue
   }
   matches.push(m)
  }
  results=matches
 }
 $('#kicker').textContent=section[3];$('#title').textContent=section[1];
 $('#libGenreBtn').hidden=$('#filter').hidden=$('#sort').hidden=$('#dice').hidden=$('#layout').hidden=$('#mosaic').hidden=collections;
 Genres.chips($('#libGenreBtn'),$('#libGenres'),filters.tag,setLibraryGenres);
 const tags=Object.entries(filters).filter(k=>k[1]&&k[0]!=='tag');
 $('#subline').innerHTML='<span>'+fmt(results.length)+(mode=='actors'?' 位演员':mode=='folders'?' 个目录':' 部作品')+'</span>'+(!collections?'<span>·</span><span>'+fmt(results.reduce((n,m)=>n+m.files.length,0))+' 个文件</span>':'')+(mode=='wall'&&!filters.tag&&!q.length&&!tags.length?'<span>·</span><button id="seeall">查看全部 '+fmt(state.total||0)+' 个文件 →</button>':'')+tags.map(([k,v])=>'<button data-unset="'+k+'">'+e(v)+' ×</button>').join('')+(mode=='wall'&&(q.length||filters.tag)?'<button id="seeall">在全部作品中搜索 →</button>':'');
 if($('#seeall'))$('#seeall').onclick=()=>go('all',filters,true,search.value);
 if(reset)page.scrollTop=0;draw(true,true)
}
let range='',frame=0;
function draw(force=false,reuse=false){
 if(page.hidden)return;
 const folder=mode=='folders',actor=mode=='actors',W=wall.clientWidth;
 const gap=18,cols=Math.max(2,Math.floor((W+gap)/((folder?245:Number($('#size').value))+gap))),w=(W-(cols-1)*gap)/cols;
 const h=folder?122:actor?w*1.18:settings.wide?w*.683:w*1.392,cell=h+(folder?18:78);
 const low=Math.max(0,Math.floor((page.scrollTop-wall.offsetTop)/cell)-1)*cols,high=Math.min(results.length,low+cols*(Math.ceil(page.clientHeight/cell)+3));
 const tag=[low,high,w,h].join('|');if(!force&&tag==range)return;range=tag;
 wall.style.height=(Math.ceil(results.length/cols)*cell+22)+'px';
 if(!results.length){wall.innerHTML='<div class="empty">'+ic('search')+'<br>没有符合条件的内容<br><button id="reset">浏览全部作品</button></div>';$('#reset').onclick=()=>go('all');return}
 if(force&&!reuse)wall.replaceChildren();
 const existing=new Map([...wall.children].map(x=>[+x.dataset.i,x]));
 for(const [i,t] of existing){
  if(!Number.isInteger(i)||i<low||i>=high||(reuse&&(t.item!==results[i]||t.layout!==tag||t.stamp!==stamp(t.item)))){
   t.remove();existing.delete(i)
  }
 }
 function stamp(m){
  return [cacheVer,settings.orig,settings.wide,m.imageVersion,users[m.key],state.reactions[m.key],m.progress?.at,m.progress?.time,m.progress?.duration].join('|')
 }
 for(let i=low;i<high;i++){
  if(existing.has(i))continue;
  const m=results[i],node=document.createElement('div');node.className='tile'+(folder?' folder':'');node.tabIndex=0;node.dataset.i=i;
  node.item=m;node.layout=tag;node.stamp=stamp(m);
  node.style.cssText='width:'+w+'px;left:'+((i%cols)*(w+gap))+'px;top:'+Math.floor(i/cols)*cell+'px;--tone:'+(206+i%8*9);
  const uri=actor?'actor/'+encodeURIComponent(m.name):folder?'':'thumb/'+encodeURIComponent(m.key);
  const img=!test&&uri?'<img alt="" decoding="async" src="/pic/'+uri+'?v='+cacheVer+'.'+(m.imageVersion||0)+'">':'';
  let art='<div style="height:'+h+'px" class="art '+(actor?'actor':settings.wide?'wide':'')+'"><div class="blank">'+ic(folder?'folder':actor?'actors':'film')+'<b>'+e(folder?(m.name.split('/').pop()||'根目录'):actor?m.name:m.code||'本地片库')+'</b><small>'+(folder?fmt(m.n)+' 部作品':actor?'':m.candidates>1&&!m.meta?'存在多个匹配':m.meta?'封面待加载':'待匹配资料')+'</small></div>'+img;
  if(folder||actor){
   node.innerHTML=art+'</div>'+(actor?'<div class="foot"><b>'+e(m.name)+'</b><span>'+m.n+' 部</span></div><div class="caption">'+(m.ltx?'LTX · '+m.ltx+' 部':'查看作品 →')+'</div>':'');
   node.title=m.name;node.onclick=()=>go('all',{[folder?'folder':'actor']:m.name});
  }else{
   const marks=['LTX','8K','4K','60FPS','VR','HDR','UC'].filter(x=>m.marks.includes(x)).slice(0,2);
   const hst=progress(m),bar=hst?'<i class="bar" style="width:'+Math.min(100,hst.time/hst.duration*100)+'%"></i>':'';
   const count=m.files.length,split=unique(m.files.map(f=>f.part)).length;
   node.innerHTML=art+'<div class="badges">'+reactionBadge(m)+marks.map(x=>'<span class="pill '+(x=='LTX'?'gold':'blue')+'">'+x+'</span>').join('')+'</div>'+(count>1?'<span class="parts">'+(split===count?count+' 分片':count+' 个文件')+'</span>':'')+'<button class="heart '+(users[m.key]?'on':'')+'" title="收藏">'+ic('heart')+'</button><button title="播放" class="quick">'+ic('play')+'</button>'+bar+'</div><div class="foot"><b>'+e(m.code||m.files[0].name.split('.').pop().toUpperCase())+'</b><span>'+e(m.year||gb(m.size))+'</span></div><div class="caption">'+e(title(m))+'</div>';
   node.onclick=ev=>{if(ev.target.closest('.heart'))fav(m.key);else if(ev.target.closest('.quick'))play(m);else details(m)};
  }
  node.onkeydown=ev=>{if(ev.key=='Enter'&&ev.target==node)node.click()};
  const next=wall.children[i-low];
  wall.insertBefore(node,next||null);
 }
}
document.addEventListener('error',ev=>{if(ev.target.tagName=='IMG')ev.target.remove()},true);
function openModal(text,small=false){shade.hidden=modal.hidden=false;modal.className=small?'small':'';modal.innerHTML=text;modal.scrollTop=0;modal.querySelector('.close').onclick=closeModal}
function closeModal(){if($('#qr'))Account.stop();modal.hidden=shade.hidden=true;modal.innerHTML='';selected=''}
const head=title=>'<div class="row"><h2>'+e(title)+'</h2><div class="stretch"></div><button class="close">'+ic('close')+'</button></div>';
function details(m){
 selected=m.key;const t=m.meta||{},h=progress(m);
 const art=!test?'<div class="poster" style="min-height:0"><img alt="" src="/pic/full/'+encodeURIComponent(m.key)+'?v='+cacheVer+'.'+(m.imageVersion||0)+'"></div>':'';
 const actorChip=(n,kind)=>'<button class="chip" data-kind="'+kind+'" data-actor="'+e(n)+'" title="查看 Wiki 演员作品"><span class="face">'+(!test?'<img alt="" src="/pic/actor/'+encodeURIComponent(n)+'">':'')+'</span>'+e(n)+'</button>';
 const chips=(t.cast||[]).map(n=>actorChip(n,'cast')).join('');
 let related=list.filter(x=>x.key!=m.key&&((t.series&&t.series==x.meta?.series)||x.cast.some(c=>m.cast.includes(c)))).slice(0,8);
 openModal(head(m.code||'作品详情')+art+'<h2 class="sensitive">'+e(title(m))+'</h2>'+(t.zh&&t.title?'<p class="intro sensitive">'+e(settings.orig?t.zh:t.title)+'</p>':'')+
 '<div class="meta">'+[t.date,t.duration,t.studio,t.label,t.director&&'导演 '+t.director,t.series,gb(m.size)].filter(Boolean).map(e).join('　·　')+'</div>'+
 '<div class="row actions"><button id="now" class="primary">'+ic('play')+(partial(h)?'继续观看 '+clock(h.time):'立即播放')+'</button><button id="save">'+ic('heart')+(users[m.key]?'取消收藏':'收藏')+'</button><button id="begin">从头播放</button></div>'+
 '<span id="movieReaction">'+reactionBadge(m)+'</span>'+m.marks.map(z=>'<span class="tag">'+e(z)+'</span>').join('')+(t.tags||[]).map(z=>'<button class="tag" title="'+e(Genres.tip(z))+'" data-tag="'+e(z.trim())+'">'+e(Genres.label(z))+'</button>').join('')+
 (chips?'<h3>演员</h3>'+chips:'')+(t.actors?.length?'<h3>男演员</h3>'+t.actors.map(n=>actorChip(n,'actors')).join(''):'')+
 '<h3>云端文件　<span class="fine">'+m.files.length+' 个</span></h3>'+
 m.files.map(f=>'<div class="file"><button class="primary" data-play="'+f.id+'">'+ic('play')+e(f.part?(/^[0-9]+$/.test(f.part)?'CD'+f.part:f.part):'播放')+'</button><div class="stretch">'+e(f.name)+'<small>'+e(f.path)+'　·　'+gb(f.bytes)+(f.ltx?'　·　LTX':'')+'</small></div><button data-path="'+f.id+'">打开目录</button></div>').join('')+
 '<h3>资料管理</h3><div class="row"><button id="match">'+(m.meta?'修改匹配':'手动匹配')+'</button><button id="cover">更换封面</button><button id="nfo">导入 NFO</button>'+(m.custom?'<button id="resetCover">还原封面</button>':'')+(m.manual?'<button id="resetMeta">自动匹配</button>':'')+'</div><div id="lookup"></div>'+
 (related.length?'<h3>片库中的相关作品</h3><div class="row">'+related.map(x=>'<button data-related="'+e(x.key)+'">'+e(x.code||'相关作品')+'</button>').join('')+'</div>':''));
 $('#now').onclick=()=>play(m);$('#begin').onclick=()=>play(m,'',false);$('#save').onclick=()=>{fav(m.key);details(m)};
 $('#nfo').onclick=()=>post('nfo',m.key);$('#cover').onclick=()=>post('cover',m.key);if($('#resetCover'))$('#resetCover').onclick=()=>post('resetCover',m.key);
 if($('#resetMeta'))$('#resetMeta').onclick=()=>post('assign',m.key,'');
 $('#match').onclick=()=>{
  $('#lookup').innerHTML='<br><div class="row"><input class="stretch" placeholder="输入正确的番号" id="query" value="'+e(m.code)+'"><button id="find">查询资料库</button></div><br><div id="answers"></div>';
  $('#find').onclick=()=>post('lookup','',$('#query').value.trim());$('#query').onkeydown=ev=>{if(ev.key=='Enter')$('#find').click()};$('#query').focus();$('#find').click();$('#lookup').scrollIntoView();
 }
}
function settingsPage(){
 selected='';const row=(name,description,button)=>'<div class="setting"><div class="stretch">'+name+'<small>'+description+'</small></div>'+button+'</div>';
 const b=(op,label)=>'<button data-op="'+op+'">'+label+'</button>';
 openModal(head('设置')+'<h3>115 账号与片库</h3>'+
 row('115 扫码登录','可选择 Mac、Windows 或 Linux。当前片库仅接受同一账号。',b('login','扫码登录'))+
 row('只读同步片库','只更新本地片库，不修改网盘文件。完整同步还会核对所有目录名。',b('deep','完整同步'))+
 row('启动时同步','在后台更新 115 文件列表。','<button id="auto">'+(settings.auto?'已开启':'已关闭')+'</button>')+
 row('标题语言','无翻译时显示原文。','<button id="lang">'+(settings.orig?'原文':'中文优先')+'</button>')+
 '<h3>作品与封面</h3>'+row('更新月份资料','扫描所选月份并更新 Wiki 与片库。翻译、LTX 和自动更新请到 Wiki 更新中心管理。','<input type="month" id="month" value="'+new Date().toISOString().slice(0,7)+'">'+b('update','更新'))+
 row('缓存匹配封面','后台请求图片源，下载全部已匹配的封面。',b('cache','开始缓存'))+
 row('重新加载失败图片','清除临时失败标记，重新加载当前页面。',b('retry','重新尝试'))+
 row('本地封面','仅缓存图片，不下载整部视频。',b('openCache','打开缓存'))+
 row('图片缓存上限','打开程序及批量缓存结束后检查容量。','<select id="limit">'+opts({0:'不限制',1:'1 GB',2:'2 GB',5:'5 GB',10:'10 GB',20:'20 GB'})+'</select>')+
 row('本地数据备份','保存片库清单、手动匹配、收藏、喜好标记及进度。',b('backup','备份'))+
 row('播放历史','仅清除本地的播放时间和进度。',b('clearHistory','清空记录'))+
 '<h3>115 Local　1.9.3</h3><p>片库同步只读，云下载须确认 · 资料和图片来自本地导入及所选来源。播放顺序优先 LTX，云端查重只比较相同内容。按 / 搜索，按 P 切换隐私模式。播放时空格暂停，方向键快进快退，F 全屏。</p>',true);
 $('#limit').value=settings.limit??5;$('#limit').onchange=()=>{settings.limit=+$('#limit').value;save()};
 $('#auto').onclick=()=>{settings.auto=!settings.auto;save();settingsPage()};
 $('#lang').onclick=()=>{settings.orig=!settings.orig;save();draw(true);settingsPage()}
}
