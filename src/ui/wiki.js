'use strict';
(()=>{
const box=$('#wiki'),navBtn=$('#wikiNav');
const q=document.createElement('input');
q.type='search';q.placeholder='搜索 Wiki · 番号、片名、演员或标签';q.maxLength=160;q.hidden=true;
search.after(q);
box.innerHTML='<div class="wkTop"><div><div class="wkLabel">AVDANYU</div><h1>Wiki</h1></div><div id="wkStats"></div><div class="stretch"></div>'+
 '<button id="wkBatch" class="primary" disabled title="按当前排序跨页选取，直接提交到默认目录，可能消耗 115 配额">'+ic('bolt')+'一键云下载 · 最多 100 条</button>'+
 '<button id="wkLayout" title="切换横版与竖版">'+ic('layout')+'</button><input aria-label="卡片大小" type="range" id="wkSize" min="140" max="296" step="12">'+
 '<select aria-label="排序" id="wkSort">'+opts({recent:'最新发行',old:'最早发行',code:'番号排序'})+'</select></div>'+
 '<div id="wkReport" hidden role="status"><div></div><button id="wkShowTasks">查看下载任务</button><button id="wkDismiss" aria-label="关闭结果">×</button></div>'+
 '<div id="actorBand" hidden></div><div class="wkBar"><div id="wkOwn"><button data-own="" class="active">全部</button><button data-own="yes">已拥有</button><button data-own="no">未拥有</button><button data-own="maybe" hidden>待核对</button></div>'+
 '<select id="wkSource" aria-label="资料来源">'+opts({'':'全部资料',links:'有下载源',main:'avdanyu 主库',extra:'LTX 补充库'})+'</select>'+
 '<select id="wkYear" aria-label="发行年份"><option value="">全部年份</option>'+Array.from({length:new Date().getFullYear()-1996},(_,i)=>'<option>'+(new Date().getFullYear()+1-i)+'</option>').join('')+'</select>'+
 '<button id="wkGenreBtn" disabled>类型标签</button><button id="wkReset">重置</button><div class="stretch"></div><span id="wkCount"></span><div class="wkPager"></div></div>'+
 '<div class="gChips" id="wkGenres" hidden></div><div id="wkNotice" role="status"></div><div id="wkGrid"></div><div class="wkPager"></div>';
const grid=$('#wkGrid'),source=$('#wkSource'),year=$('#wkYear'),sort=$('#wkSort'),size=$('#wkSize');
let ownership='',sequence=0,timer,result=null,working='',keepPos=false,openId=0,busy=false;
const messages=new Map();
const batch=$('#wkBatch'),report=$('#wkReport');
let submitting=false;
function updateBatch(){
 batch.disabled=busy||submitting||!result?.count||!$('#progress').hidden;
}
batch.onclick=()=>{
 if(batch.disabled)return;
 submitting=true;report.hidden=true;updateBatch();
 post('wikiBatch',String(sequence))
};
$('#wkShowTasks').onclick=()=>{$('#cloudNav').click();$('#tasksTab').click()};
$('#wkDismiss').onclick=()=>{report.hidden=true};
function batchDone(d){
 submitting=false;updateBatch();
 const stats=['115 已接收 '+d.accepted+' 条'];
 for(const [n,label] of [[d.failed,'失败'],[d.unknown,'待核实'],[d.skipped,'未发送'],[d.duplicates,'跳过重复'],[d.owned,'跳过已有'],[d.conflicts,'番号冲突']]){
  if(n)stats.push(label+' '+n+' 条')
 }
 if(d.path)stats.push('保存到 '+d.path);
 report.firstChild.textContent=stats.join('  ·  ')+(d.message?'。'+d.message:'');
 report.hidden=false;
 if(!test)toast(d.message||'Wiki 云下载已提交 '+d.accepted+' 条')
}
Live.setup({read,render,get:()=>({text:q.value,number:result?.number||1,genreFilter,ownership,source:source.value,year:year.value,sort:sort.value}),restore:v=>{
 q.value=v.text||'';genreFilter=v.genreFilter;choose(v.ownership);source.value=v.source;year.value=v.year;sort.value=v.sort;read(v.number||1)
}});
let genreList=null,genreFilter=null;
function selectGenres(value){genreFilter=value;read()}
$('#wkGenreBtn').onclick=()=>Genres.show('Wiki',genreList,genreFilter,selectGenres);
function read(n=1,keep=false){
 clearTimeout(timer);
 if(box.hidden)return;
 Live.active();
 Genres.chips($('#wkGenreBtn'),$('#wkGenres'),genreFilter,selectGenres);
 keepPos=keep;busy=true;updateBatch();grid.inert=true;
 $('#wkNotice').textContent='正在读取本地资料…';
 post('wikiRead',String(++sequence),q.value.trim(),{page:n,preferences:Live.preferences(),ownership,genres:genreFilter?.names||[],join:genreFilter?.join||'any',needGenres:genreList?0:1,source:source.value,year:year.value,sort:sort.value})
}
let backMovie='';
window.wikiActor=(kind,name)=>{
 const from=selected;
 closeModal();
 if(box.hidden){backMovie=from;open(false)}
 Live.reset();choose('');genreFilter=null;source.value=year.value=q.value='';sort.value='recent';
 Live.actor(kind,name);read()
};
function open(initial){
 if(!box.hidden)return;
 closeModal();clearTimeout(debounce);page.hidden=true;box.hidden=false;q.hidden=false;search.hidden=true;
 navBtn.classList.add('active');document.body.classList.add('wikiOpen');$('#back').disabled=false;
 size.value=settings.size||188;if(initial!==false)read(result?.number||1,true)
}
function leave(returnToMovie=false){
 if(box.hidden)return;
 clearTimeout(timer);sequence++;closeModal();box.hidden=true;Live.css();page.hidden=false;q.hidden=true;search.hidden=false;
 navBtn.classList.remove('active');document.body.classList.remove('wikiOpen');$('#back').disabled=!back.length;draw(true);
 const m=returnToMovie===true&&backMovie?list.find(x=>x.key===backMovie):null;backMovie='';if(m)details(m)
}
window.leaveWiki=leave;
navBtn.onclick=open;
for(const s of ['#back','#nav','#cloudNav','#tidyNav'])$(s).addEventListener('click',ev=>{
 if(box.hidden)return;
 if(s=='#back'){ev.stopImmediatePropagation();if(!modal.hidden){closeModal();return}}
 leave(s=='#back')
},true);
window.addEventListener('keydown',ev=>{
 if(box.hidden||!modal.hidden||$('#genrePicker').open)return;
 if(ev.key=='Escape'){
  ev.stopImmediatePropagation();ev.preventDefault();
  if(q.value){q.value='';read()}else leave(true)
 }else if(!['INPUT','SELECT','TEXTAREA'].includes(ev.target.tagName)){
  if(ev.key=='/'){ev.preventDefault();ev.stopImmediatePropagation();q.focus()}
  if(ev.key=='Backspace'){ev.stopImmediatePropagation();leave(true)}
 }
},true);
function choose(v){
 ownership=v;for(const b of $('#wkOwn').children)b.classList.toggle('active',b.dataset.own===v)
}
function reset(text=''){
 Live.reset();genreFilter=null;choose('');q.value=text;source.value=year.value='';sort.value='recent';read()
}
$('#wkOwn').onclick=ev=>{if(ev.target.dataset.own!=null){choose(ev.target.dataset.own);read()}};
$('#wkReset').onclick=()=>reset();
for(const control of [source,year,sort])control.onchange=()=>read();
q.oninput=ev=>{clearTimeout(timer);sequence++;busy=true;updateBatch();if(!ev.isComposing)timer=setTimeout(()=>read(),280)};
q.onkeydown=ev=>{if(ev.key=='Enter'&&!ev.isComposing)read()};
size.oninput=()=>{settings.size=+size.value;$('#size').value=size.value;grid.style.setProperty('--wkSize',size.value+'px')};
size.onchange=save;$('#wkLayout').onclick=()=>{settings.wide=!settings.wide;save();render()};
function pager(){
 const {number:n,pages:last,count}=result;
 for(const bar of box.querySelectorAll('.wkPager')){
  bar.hidden=!count;
  bar.innerHTML='<button '+(n<=1?'disabled':'')+'>上一页</button><input aria-label="输入页码并回车" type="number" min="1" max="'+last+'" value="'+n+'"><span>/ '+fmt(last)+' 页</span><button '+(n>=last?'disabled':'')+'>下一页</button>';
  bar.firstChild.onclick=()=>read(n-1);bar.lastChild.onclick=()=>read(n+1);
  const jump=bar.querySelector('input');
  jump.onkeydown=ev=>{if(ev.key=='Enter')read(Math.max(1,Math.min(last,Math.floor(+jump.value||1))))}
 }
}
function label(r){return r.owned?'✓ 已拥有':r.ambiguous?'待核对':'未拥有'}
function name(r){return (settings.orig?r.meta.title:r.meta.zh)||r.meta.title||r.code||'未命名作品'}
function render(){
 if(!result)return;
 const y=box.scrollTop;
 const {rows,total,owned,count,available}=result;Live.active();
 $('#wikiTotal').textContent=fmt(total);
 $('#wkStats').textContent=fmt(total)+' 部  ·  已拥有 '+fmt(owned)+' 部  ·  有下载源 '+fmt(available)+' 部';
 if(Live.person())$('#wkStats').textContent='演员目录';
 $('#wkStats').title='拥有状态以最近同步的 115 片库为准';
 const actor=Live.person(),band=$('#actorBand');
 band.hidden=!actor;
 band.innerHTML=actor?'<span class="face">'+(test?'':'<img alt="" src="/pic/actor/'+encodeURIComponent(actor.name)+'">')+'</span><div><small>演员作品 · 含关联别名</small><h2>'+e(actor.name)+'</h2></div><div class="stretch"></div><span class="actorNumbers">当前条件下 '+fmt(result.hits)+' 部　<b>已拥有 '+fmt(result.have)+'</b>　未拥有 '+fmt(result.miss)+(result.unsure?'　待核对 '+fmt(result.unsure):'')+'</span>':'';
 for(const [key,title,n] of [['','全部',result.hits],['yes','已拥有',result.have],['no','未拥有',result.miss],['maybe','待核对',result.unsure]]){
  const b=$('#wkOwn [data-own="'+key+'"]');b.hidden=key==='maybe'&&!n&&ownership!==key;
  b.textContent=title+(actor?' '+fmt(n):'')
 }
 $('#wkCount').textContent=fmt(count)+' 个结果';
 $('#wkNotice').textContent=count?'':'没有符合条件的作品，试试重置筛选或更换关键词。';
 pager();grid.style.setProperty('--wkSize',size.value+'px');
 grid.innerHTML=rows.map((r,i)=>{
  if(Live.isTable())return Live.table(r,i,name(r),label(r));
  const m=r.meta,code=r.code||'暂无番号',src='/pic/thumb/wiki-'+m.mid;
  return '<div role="button" tabindex="0" class="tile" data-index="'+i+'" style="--tone:'+(206+i%8*9)+'">'+
   '<div class="art '+(settings.wide?'wide':'')+'"><div class="blank">'+ic('film')+'<b>'+e(code)+'</b><small>暂无封面</small></div>'+
   (test?'':'<img loading="lazy" decoding="async" alt="" src="'+src+'">')+
   '<div class="badges"><span class="pill '+(r.owned?'wkHave':r.ambiguous?'gold':'wkMissing')+'">'+label(r)+'</span></div>'+
   (Live.badge(m.mid)?'<span class="wkMy">'+e(Live.badge(m.mid))+'</span>':'')+
   (r.links.length?'<span class="parts" title="有可提交的下载源">LTX ↓</span>':'')+'</div>'+
   '<div class="foot"><b>'+e(code)+'</b><span>'+e(m.date?.slice(0,10)||'')+'</span></div><div class="caption">'+e(name(r))+'</div></div>'
 }).join('');
 box.scrollTop=keepPos?y:0
}
grid.onclick=ev=>{const tile=ev.target.closest('.tile');if(tile&&!busy)detail(result.rows[+tile.dataset.index])};
grid.onkeydown=ev=>{if(ev.key=='Enter'||ev.key==' '){ev.preventDefault();ev.target.click()}};
function detail(r){
 const m=r.meta,links=r.links,local=list.find(x=>x.key===r.owned);
 selected='';openId=m.mid;
 const chip=n=>'<button class="chip" data-wk="'+e(n)+'"><span class="face">'+(test?'':'<img alt="" src="/pic/actor/'+encodeURIComponent(n)+'">')+'</span>'+e(n)+'</button>';
 const meta=[m.date,m.duration,m.studio,m.label,m.director&&'导演 '+m.director,m.series].filter(Boolean);
 const art=test?'':'<div class="poster" style="min-height:0"><img alt="" src="/pic/full/wiki-'+m.mid+'"></div>';
 openModal(head(r.code||'作品详情')+
 '<div class="wkActions"><div class="row"><span class="pill '+(local?'wkHave':'')+'">'+label(r)+'</span>'+
 (local?'<button id="wkLocal">'+ic('play')+'查看我的版本</button>':'')+
 '<div class="stretch"></div><button id="wkStage" title="仅加入本机暂存清单，不会提交任务">添加到云下载</button><button class="primary" id="wkAdd">云下载到我的115</button></div>'+
 (links.length?'<div class="row wkPick"><span>保存至 /云下载</span><select id="wkLink" aria-label="选择下载源">'+links.map((l,i)=>'<option value="'+l.rid+'">'+(i+1)+' · '+e(l.source)+' · '+e(l.type)+(l.size?' · '+gb(l.size):'')+'</option>').join('')+'</select></div><div class="sensitive" id="wkFile"></div>':'')+
 '<div id="wkMessage" role="status"></div><button id="wkTasks">'+(links.length?'查看下载任务':'自行添加链接')+' →</button></div>'+
 art+'<h2 class="sensitive">'+e(name(r))+'</h2>'+(m.zh&&m.title?'<p class="intro sensitive">'+e(settings.orig?m.zh:m.title)+'</p>':'')+
 '<div class="meta">'+meta.map(e).join('　·　')+'</div>'+
 m.tags.map(n=>'<button class="tag" title="加入类型筛选 · '+e(Genres.tip(n))+'" data-wk-tag="'+e(n.trim())+'">'+e(Genres.label(n))+'</button>').join('')+
 (m.cast.length?'<h3>演员</h3>'+m.cast.map(chip).join(''):'')+
 (m.actors.length?'<h3>男演员</h3>'+m.actors.map(chip).join(''):'')+
 '<p>资料来自 '+(r.extra?'LTX 补充库':'avdanyu 主库')+'　'+unique(m.codes).map(e).join(' · ')+'</p>');
 for(const b of modal.querySelectorAll('[data-wk]'))b.onclick=()=>{closeModal();reset(b.dataset.wk)};
 for(const b of modal.querySelectorAll('[data-wk-tag]'))b.onclick=()=>{
  closeModal();selectGenres({names:unique([...(genreFilter?.names||[]),b.dataset.wkTag]),join:genreFilter?.join||'any'})
 };
 if(local)$('#wkLocal').onclick=()=>details(local);
 $('#wkTasks').onclick=()=>{$('#cloudNav').click();$(links.length?'#tasksTab':'#newTab').click()};
 Live.decorate(r);
 const pick=$('#wkLink'),btn=$('#wkAdd'),msg=$('#wkMessage');
 const stage=$('#wkStage');
 if(!pick){stage.disabled=btn.disabled=true;msg.textContent='资料库没有可确认的正片链接。';return}
 const update=()=>{
  const choice=links[pick.selectedIndex],id=String(choice.rid),reply=messages.get(id);
  $('#wkFile').textContent=choice.name;
  const same=local?.files.some(f=>choice.size>0&&choice.size===f.bytes&&f.ltx>0);
  const saved=window.cloudDrafts.some(z=>z.digest===choice.digest);
  stage.textContent=saved?'已暂存 · 查看清单':'添加到云下载';
  stage.disabled=!!working||!!reply?.ok||!!reply?.unknown;
  btn.disabled=!!working||!!reply?.ok||!!reply?.unknown;pick.disabled=!!working;
  msg.textContent=working===id?'正在核对目录和已有任务…':reply?.message||
   (same?'片库已有相同大小的 LTX 文件，请核对版本。':local?'你已拥有此作品，点击将另行提交所选版本。':saved?'已暂存，尚未提交。可继续选片，或进入云下载统一提交。':'「添加到云下载」只暂存。「云下载到我的115」立即提交，可能消耗配额。')
 };
 pick.onchange=update;
 stage.onclick=()=>{
  const l=links[pick.selectedIndex];
  if(window.cloudDrafts.some(z=>z.digest===l.digest)){$('#cloudNav').click();$('#draftTab').click();return}
  stage.disabled=true;post('draftAdd',String(m.mid),String(l.rid))
 };
 btn.onclick=()=>{if(btn.disabled)return;working=pick.value;update();post('wikiAdd',String(m.mid),working)};
 update()
}
web.addEventListener('message',ev=>{
 const {op,data:d}=ev.data;
 if(op==='progress')updateBatch();
 if(op==='wikiBatchDone')batchDone(d);
 if(op==='drafts'&&$('#wkLink'))$('#wkLink').onchange();
 if(op=='wikiReload'){closeModal();toast('资源已保存到本机');read(result?.number||1,true)}
 if(op=='wikiChanged'){genreList=null;messages.clear()}
 if(op=='refresh'&&!box.hidden)read(result?.number||1,true);
 if((op=='data'||op=='card')&&!box.hidden){$('#back').disabled=false;read(result?.number||1,true)}
 if(op=='wikiPage'&&d.token===String(sequence)&&!box.hidden){
  busy=false;grid.inert=false;
  if(d.error){result=null;updateBatch();$('#wkNotice').textContent=d.error;grid.replaceChildren();for(const b of box.querySelectorAll('.wkPager'))b.hidden=true;return}
  if(d.genres){genreList=d.genres;$('#wkGenreBtn').disabled=false}
  result=d.result;updateBatch();render();Live.remember();
  if($('#wkAdd')){const r=result.rows.find(x=>x.meta.mid===openId);if(r)detail(r);else closeModal()}
 }
 if(op=='wikiResult'){
  working='';messages.set(d.arg,d);if(!test)toast(d.message);$('#wkLink')?.onchange()
 }
});
if(test)window.wikiUITest=async()=>{
 const wait=async()=>{for(let i=0;i<240&&busy;i++)await new Promise(r=>setTimeout(r,25));if(busy||!result)throw Error('wiki timeout')};
 const local=list.find(m=>m.meta?.cast?.length&&m.meta.mid>0);
 details(local);const n=local.meta.cast[0];modal.querySelector('[data-actor]').click();await wait();
 const counts={have:result.have,miss:result.miss,unsure:result.unsure,hits:result.hits};
 let actorOK=!$('#actorBand').hidden&&$('#actorBand h2').textContent===n&&result.have>0&&result.hits===result.have+result.miss+result.unsure;
 $('#wkOwn [data-own="yes"]').click();await wait();actorOK=actorOK&&result.count===counts.have&&result.rows.every(r=>!!r.owned);
 $('#wkOwn [data-own="no"]').click();await wait();actorOK=actorOK&&result.count===counts.miss&&result.rows.every(r=>!r.owned&&!r.ambiguous);
 $('#back').click();actorOK=actorOK&&!modal.hidden&&selected===local.key;closeModal();
 navBtn.click();reset();await wait();
 const all=result.total;let ok=actorOK&&grid.children.length===60&&box.scrollWidth<=box.clientWidth;
 $('.wkPager').lastChild.click();await wait();ok=ok&&result.number===2;
 $('#tableBtn').click();ok=ok&&grid.querySelectorAll('.wkRecord').length===60;
 batch.click();
 const guarded=batch.disabled;
 for(let i=0;i<240&&submitting;i++)await new Promise(r=>setTimeout(r,25));
 const batchOK=guarded&&!submitting&&!report.hidden&&report.textContent.includes('115 已接收 100 条')&&report.textContent.includes('/模拟目录');
 $('#wkDismiss').click();ok=ok&&batchOK&&report.hidden&&!batch.disabled;
 $('#tableBtn').click();
 $('#feedBtn').click();ok=ok&&!!$('#feedMonth');closeModal();
 $('#wkSpace').click();ok=ok&&!!$('#wkRules');closeModal();
 $('#wkMonth').value='12';$('#wkMonth').onchange();await wait();ok=ok&&result.count>0&&result.count<all;
 $('#wkMonth').value='';
 $('#wkPeople').click();
 for(let j=0;j<250&&!$('#facetList button');j++)await new Promise(r=>setTimeout(r,25));
 if(!$('#facetList button'))throw Error('facet timeout');
 $('#facetList button').click();await wait();ok=ok&&result.count>0&&result.count<all;
 reset();await wait();
 $('#wkGenreBtn').click();
 const chosen=genreList.slice(0,2).map(x=>x.name);
 ok=ok&&$('#gOptions span').textContent===Genres.label(chosen[0])&&$('#gOptions button').dataset.name===chosen[0];
 $('#gOptions').children[0].click();$('#gOptions').children[1].click();$('#gApply').click();await wait();
 const any=result.count;
 ok=ok&&result.number===1&&result.rows.every(r=>Genres.matches(r.meta.tags,genreFilter));
 $('#wkGenreBtn').click();$('#gJoin').lastChild.click();$('#gApply').click();await wait();
 ok=ok&&result.count>0&&result.count<any&&result.rows.every(r=>chosen.every(n=>r.meta.tags.some(x=>x.trim()===n)));
 const both=result.count;
 source.value='links';choose('no');read();await wait();
 ok=ok&&result.count>0&&result.count<both&&result.rows.every(r=>r.links.length&&!r.owned&&Genres.matches(r.meta.tags,genreFilter));
 source.value='';choose('');
 $('#wkGenres button').click();await wait();ok=ok&&result.count===genreList[1].count;
 $('#wkReset').click();await wait();ok=ok&&result.count===all&&$('#wkGenres').hidden;
 source.value='links';choose('no');read();await wait();
 const waitDraft=async n=>{for(let j=0;j<180&&window.cloudDrafts.length!==n;j++)await new Promise(r=>setTimeout(r,25));if(window.cloudDrafts.length!==n)throw Error('draft count '+n)};
 for(let i=0;i<2;i++){grid.children[i].click();$('#wkStage').click();await waitDraft(i+1);closeModal()}
 $('#cloudNav').click();let draftsOK=!$('#draftPanel').hidden&&$('#draftRows').children.length===2&&!$('#review').disabled;
 $('#review').click();for(let j=0;j<180&&$('#pickBar').hidden;j++)await new Promise(r=>setTimeout(r,25));
 draftsOK=draftsOK&&!$('#pickBar').hidden&&$('#reviewRows').querySelectorAll('label').length===2;
 $('#submitCloud').click();draftsOK=draftsOK&&!!$('#yesAdd');closeModal();
 for(let i=1;i>=0;i--){$('#draftRows button').click();await waitDraft(i)}
 ok=ok&&draftsOK;
 navBtn.click();await wait();
 grid.firstChild.click();ok=ok&&!$('#wkAdd').disabled&&!!$('#wkLink');
 $('#wkAdd').click();for(let i=0;i<80&&working;i++)await new Promise(r=>setTimeout(r,25));
 ok=ok&&$('#wkAdd').disabled&&$('#wkMessage').textContent=='模拟提交';closeModal();
 reset('MIRD-270');await wait();grid.firstChild.click();ok=ok&&!!$('#wkLocal');
 const img=new Image();img.src='/pic/thumb/wiki-'+result.rows[0].meta.mid;await img.decode();ok=ok&&img.naturalWidth>0;
 $('#wkFav').click();$('#wkSeen').click();ok=ok&&!!$('#wkMarks')&&!!$('.wkMy');
 $('#wkLocal').click();ok=ok&&!!$('#now');closeModal();
 $('#wkStatus').value='favorite';$('#wkStatus').onchange();await wait();ok=ok&&result.count===1;
 reset('电影');await wait();ok=ok&&result.count>0&&result.count<all;
 reset();await wait();const empty=result.rows.findIndex(r=>!r.links.length);
 if(empty>=0){grid.children[empty].click();ok=ok&&$('#wkAdd').disabled;closeModal()}
 if(location.search.includes('wiki=1')){
  source.value='links';read();await wait();
  grid.querySelectorAll('b').forEach((b,i)=>b.textContent='DEMO-'+(101+Math.floor(i/2)));
  grid.querySelectorAll('.caption').forEach(x=>x.textContent='作品资料 · 影片名称');
  $('#feedBtn').click();
  return {ok,all}
 }
 $('#back').click();return {ok:!!ok&&!page.hidden&&box.hidden,all,actorOK,counts,draftsOK,batchOK}
}
})();
