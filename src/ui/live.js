'use strict';
const Live=(()=>{
const types={cast:'女演员',actors:'男演员',director:'导演',studio:'片商',label:'厂牌',series:'系列'};
const sections={'':'全部状态',favorite:'我的收藏',seen:'已看',unseen:'未看',history:'浏览历史',rated:'已评分',trash:'回收站',blocked:'已屏蔽'};
let previous=null,model,api,facets=[],status='',tag='',notice,seq=0,latest='',rowId,personal;
const defaults=()=>({marks:{},history:[],saved:[],pins:[],blocked:[],table:false,light:false,aliases:{},resume:null});
model=defaults();
const persist=()=>{if(!test)post('wikiProfile','',JSON.stringify(model))};
const css=()=>{document.body.classList.toggle('wikiLight',!!model.light&&!!$('#wiki')&&!$('#wiki').hidden);$('#wkGrid')?.classList.toggle('wkTable',model.table)};
const value=id=>model.marks[id]||{};
const button=(id,title,icon='')=>'<button id="'+id+'">'+(icon?ic(icon):'')+e(title)+'</button>';
const request=(k,v='',more={})=>{if(!test||k==='status')post('feed',k,v,more)};
const monthNow=()=>{const d=new Date();return d.getFullYear()+'-'+String(d.getMonth()+1).padStart(2,'0')};
function updateStatus(){
 if(!notice)return;
 const {state:s,busy,phase}=notice;
 $('#feedBtn').textContent=notice.fetchingArchive?'补齐历史…':busy?'更新中…':'更新中心';
 if(!$('#feedPanel'))return;
 $('#feedPanel').querySelectorAll('[data-job]').forEach(b=>b.disabled=busy);
 $('#feedStop').hidden=!busy||notice.fetchingArchive;
 const active=s.archiveMode==='pending',done=s.archiveMode==='done';
 $('#archiveState').textContent=[s.archive,s.archiveMode==='paused'?'已暂停':s.archiveError].filter(Boolean).join(' · ');
 $('#archiveStart').hidden=done||(active&&!s.archiveError);
 $('#archiveStart').disabled=busy;
 $('#archiveStart').textContent=s.archiveMode==='bundled'?'重新核对历史归档':s.archiveMode?'继续获取':'获取历史资料';
 $('#archivePause').hidden=!active;
 $('#archivePause').disabled=false;
 $('#feedText').textContent=busy?phase:(s.reports||'可使用现有资料离线浏览。');
 $('#feedAuto').checked=s.auto;$('#feedZh').checked=s.translateAuto;
 for(const id of ['works','pool','translate','avatars'])$('#sync'+id).textContent=s[id]||'尚未更新';
 $('#zhLeft').textContent=fmt(s.queue);
 $('#feedLast').textContent=s.last?'最近一次全部成功　'+s.last:'尚未完成全部更新';
}
function center(){
 const job=(id,title,info,label,add='')=>'<div class="feedItem"><b>'+title+'</b><time id="sync'+id+'"></time><p>'+info+'</p><div class="row">'+add+'<button data-job="'+id+'">'+label+'</button></div></div>';
 openModal(head('Wiki 更新中心')+'<div id="feedPanel"><p id="feedLast"></p><div class="row actions"><button class="primary" data-job="all">'+ic('sync')+'立即更新全部</button><button id="feedStop" hidden>停止更新</button></div>'+
 '<div id="feedText" role="status"></div>'+
 '<div class="feedItem"><b>avdanyu 历史资料</b><p id="archiveState"></p><p>日常只需更新近期作品。手动核对历史归档可能需要数小时，可暂停或续传。</p><div class="row"><button data-job="archive" id="archiveStart">获取历史资料</button><button data-job="pauseArchive" id="archivePause" hidden>暂停获取</button></div></div>'+
 job('works','作品与封面资料','当前月检查新作品。指定月份可扫描整月，已有数据只补缺失字段。','更新所选月','<input id="feedMonth" type="month" value="'+monthNow()+'">')+
 job('pool','LTX 公开资源','合并新链接并同步撤回记录。不会自动下载或上传你的资料。','刷新资源池')+
 job('translate','中文标题','待处理 <span id="zhLeft">—</span> 条。每次最多 300 条。仅将资料源的公开标题发送到 Google 翻译。','补充翻译')+
 job('avatars','人物头像','从 Gfriends 公开库按姓名查找，每轮最多补充 60 张。','补齐头像')+
 '<label><input id="feedAuto" type="checkbox"> 每天启动后自动更新一次，运行中跨日也会检查</label>'+
 '<label><input id="feedZh" type="checkbox"> 自动和全部更新时翻译缺失标题，每轮最多 80 条</label></div>',true);
 $('#feedPanel').onclick=ev=>{const el=ev.target.closest('button[data-job]');if(el)request(el.dataset.job,$('#feedMonth').value)};
 $('#feedStop').onclick=()=>request('cancel');
 $('#feedAuto').onchange=$('#feedZh').onchange=()=>request('options','',{auto:$('#feedAuto').checked,translateAuto:$('#feedZh').checked});
 updateStatus();request('status')
}
function preferences(){
 const ids=Object.keys(model.marks).map(Number),marks=ids.filter(i=>value(i).trash);
 const subset=ids.filter(i=>(!tag||value(i).tags?.includes(tag)));
 let include=null,exclude=status==='trash'?[]:marks;
 if(status==='history')include=model.history;
 if(status==='trash')include=marks;
 if(status==='favorite'||status==='seen')include=ids.filter(i=>value(i)[status]);
 if(status==='rated')include=ids.filter(i=>value(i).rating);
 if(status==='unseen')exclude=exclude.concat(ids.filter(i=>value(i).seen));
 if(tag){const keep=new Set(subset);include=include?include.filter(i=>keep.has(i)):subset}
 return {month:$('#wkMonth').value,include,exclude,byHistory:status==='history',facets,blocked:status==='trash'?[]:model.blocked,onlyBlocked:status==='blocked',aliases:model.aliases}
}
const same=(a,b)=>a.kind===b.kind&&a.name===b.name;
function select(f){
 if(!facets.some(x=>same(x,f)))facets.push(f);
 closeModal();api.read()
}
function active(){
 const b=$('#moreChips');b.hidden=!(facets.length||tag);
 b.innerHTML=facets.map((f,i)=>'<button data-index="'+i+'">'+types[f.kind]+' · '+e(f.name)+' ×</button>'+(['cast','actors','director'].includes(f.kind)?'<button title="在来源网站按公开姓名检索并补全资料" data-fill="'+i+'">查漏</button>':'')).join('')+(tag?'<button data-clear="1">'+e(tag)+' ×</button>':'');
 b.onclick=ev=>{if(ev.target.dataset.fill!=null){center();request('person',facets[ev.target.dataset.fill].name);return}if(ev.target.dataset.clear)tag='';else if(ev.target.dataset.index!=null)facets.splice(+ev.target.dataset.index,1);else return;api.read()};
 $('#wkStatus').value=status;css();
 $('#tableBtn').innerHTML=ic(model.table?'grid':'layout')+(model.table?'海报':'表格');
 if($('#wkLight'))$('#wkLight').textContent=model.light?'深色':'浅色'
}
function lookup(kind='cast',query=''){
 openModal(head('人物与分类')+'<div class="row"><select id="facetKind">'+opts(types)+'</select><input id="facetName" class="stretch" type="search" placeholder="按名称或别名查找" maxlength="80"></div>'+
 '<p>选择名称加入联合筛选。点击星号收藏人物或分类。显示最常见的 150 项。</p><div class="gChips" id="pinList"></div><div id="facetList"></div>');
 const k=$('#facetKind'),q=$('#facetName');k.value=kind;q.value=query;
 const refresh=()=>{latest=k.value+'|'+q.value;$('#facetList').textContent='读取中…';post('wikiFacets',k.value,q.value)};
 k.onchange=refresh;q.oninput=()=>{clearTimeout(seq);seq=setTimeout(()=>{if($('#facetName')===q)refresh()},220)};
 pins();refresh()
}
function pins(){
 const box=$('#pinList');if(!box)return;
 box.innerHTML=model.pins.map((p,i)=>'<button data-pin="'+i+'">'+types[p.kind]+' · '+e(p.name)+'</button>').join('');
 box.onclick=ev=>{if(ev.target.dataset.pin!=null)select(model.pins[ev.target.dataset.pin])}
}
function options(d){
 const box=$('#facetList');if(!box||d.key+'|'+d.arg!==latest)return;
 box.innerHTML=d.matches.map((r,i)=>{
  const on=model.pins.some(x=>same(x,{kind:d.key,name:r.name}));
  return '<div class="facetRow"><button data-choice="'+i+'">'+(d.key.startsWith('act')||d.key==='cast'?'<span class="face">'+(test?'':'<img loading="lazy" alt="" src="/pic/actor/'+encodeURIComponent(r.name)+'">')+'</span>':'')+
  '<span class="stretch">'+e(r.name)+'</span><small>'+fmt(r.count)+'</small></button><button title="收藏" data-star="'+i+'">'+(on?'★':'☆')+'</button></div>'
 }).join('')||'<p>没有匹配的名称</p>';
 box.onclick=ev=>{
  const el=ev.target.closest('button');if(!el)return;
  const f={kind:d.key,name:d.matches[el.dataset.choice??el.dataset.star].name};
  if(el.dataset.star!=null){
   if(model.pins.some(x=>same(x,f)))model.pins=model.pins.filter(x=>!same(x,f));else model.pins.push(f);
   persist();pins();el.textContent=model.pins.some(x=>same(x,f))?'★':'☆'
  }else select(f)
 }
}
const current=()=>({...api.get(),month:$('#wkMonth').value,facets:[...facets],status,tag});
function restore(v){$('#wkMonth').value=v.month||'';facets=v.facets||[];status=v.status||'';tag=v.tag||'';api.restore(v)}
function manage(){
 const tags=unique(Object.values(model.marks).flatMap(x=>x.tags||[]));
 openModal(head('我的 Wiki')+'<div id="personal"><div class="row">'+button('wkLight',model.light?'深色':'浅色')+button('wkResume','上次浏览位置')+'</div>'+
 '<h3>保存搜索与筛选</h3><div class="row"><input class="stretch" id="wkSavedName" maxlength="60" placeholder="输入名称以保存当前组合">'+button('saveQuery','保存')+'</div><div id="savedQueries"></div>'+
 '<h3>我的标签</h3><div id="myTags" class="gChips">'+(tags.map((t,i)=>'<button data-t="'+i+'">'+e(t)+'</button>').join('')||'在作品详情中添加个人标签')+'</div>'+
 '<h3>屏蔽词</h3><p>每行一个，最多 50 个。可在「已屏蔽」中查看匹配的作品。</p><textarea id="forbid" maxlength="2400"></textarea>'+
 '<h3>人物别名</h3><p>用于人物联合筛选。每行一组，用逗号隔开多个名字。</p><textarea id="aliasEdit" maxlength="3000"></textarea><div class="row actions"><button class="primary" id="wkRules">保存规则</button></div></div>',true);
 $('#wkResume').disabled=!previous;
 $('#wkResume').onclick=()=>{closeModal();restore(previous)};
 $('#wkLight').onclick=()=>{model.light=!model.light;persist();css();$('#wkLight').textContent=model.light?'深色':'浅色'};
 $('#myTags').onclick=ev=>{if(ev.target.dataset.t!=null){tag=tags[ev.target.dataset.t];closeModal();api.read()}};
 $('#forbid').value=model.blocked.join('\n');$('#aliasEdit').value=Object.values(model.aliases).map(x=>x.join(', ')).join('\n');
 $('#wkRules').onclick=()=>{
  model.blocked=unique($('#forbid').value.split('\n').map(x=>x.trim())).slice(0,50);
  model.aliases={};
  for(const line of $('#aliasEdit').value.split('\n')){const parts=unique(line.split(/[,，]/).map(x=>x.trim()));if(parts.length>1)model.aliases[parts[0]]=parts.slice(0,12)}
  persist();closeModal();api.read()
 };
 const draw=()=>$('#savedQueries').innerHTML=model.saved.map((s,i)=>'<div class="row"><button class="stretch" data-load="'+i+'">'+e(s.name)+'</button><button data-del="'+i+'">移除</button></div>').join('');
 $('#wkSavedName').value=api.get().text;
 $('#saveQuery').onclick=()=>{const name=$('#wkSavedName').value.trim();if(!name)return toast('请填写组合名称');model.saved.unshift({name,query:current()});persist();draw()};
 $('#savedQueries').onclick=ev=>{
  const d=ev.target.dataset;
  if(d.load!=null){closeModal();restore(model.saved[d.load].query)}
  if(d.del!=null){model.saved.splice(+d.del,1);persist();draw()}
 };draw()
}
function setup(actions){
 api=actions;
 $('.wkTop .stretch').insertAdjacentHTML('afterend',button('feedBtn','更新中心','sync')+button('tableBtn','表格','layout'));
 $('.wkBar').insertAdjacentHTML('afterend','<div id="plusBar"><select id="wkMonth" aria-label="发行月份"><option value="">全年</option>'+Array.from({length:12},(_,i)=>'<option value="'+String(i+1).padStart(2,'0')+'">'+(i+1)+' 月</option>').join('')+'</select><select id="wkStatus" aria-label="个人状态">'+opts(sections)+'</select>'+button('wkPeople','人物与分类','actors')+button('wkSpace','我的 Wiki','star')+'<div class="gChips" id="moreChips" hidden></div></div>');
 $('#feedBtn').onclick=center;$('#wkPeople').onclick=()=>lookup();$('#wkSpace').onclick=manage;
 $('#tableBtn').onclick=()=>{model.table=!model.table;persist();active();api.render()};
 $('#wkMonth').onchange=()=>api.read();
 $('#wkStatus').onchange=()=>{status=$('#wkStatus').value;api.read()};
 request('status')
}
function badge(id){
 const v=value(id);
 return (v.favorite?'★ ':'')+(v.seen?'已看 ':'')+(v.rating?v.rating+' 星':'')
}
function table(row,i,title,label){
 const m=row.meta;
 return '<div class="tile wkRecord" role="button" tabindex="0" data-index="'+i+'"><b>'+e(row.code||'—')+'</b><div class="wkTitle sensitive">'+e(title)+'</div><span>'+e(m.cast.slice(0,3).join('、'))+'</span><span>'+e(m.date)+'</span><small class="'+(row.owned?'tableHave':'tableMissing')+'">'+label+' '+(row.links.length?'LTX':'')+' '+badge(m.mid)+'</small></div>'
}
function decorate(r){
 const m=r.meta,id=m.mid;
 model.history=[id,...model.history.filter(x=>x!==id)].slice(0,2000);persist()
 rowId=id;
 let item=value(id);
 $('.wkActions').insertAdjacentHTML('afterend','<div id="wkMarks" class="row"></div>');
 const bar=$('#wkMarks');
 function paint(){
 bar.innerHTML=button('wkFav',item.favorite?'已收藏':'收藏','heart')+button('wkSeen',item.seen?'已看':'标为已看')+
 '<select aria-label="评分" id="wkRate"><option value="0">未评分</option>'+[1,2,3,4,5].map(n=>'<option value="'+n+'">'+n+' 星</option>').join('')+'</select>'+
 button('wkEdit','标签与译名')+button('wkTrash',item.trash?'还原作品':'移到回收站')+
 (item.tags||[]).map(t=>'<span class="tag">'+e(t)+'</span>').join('');
 $('#wkRate').value=item.rating||0;
 const set=(k,v)=>{item[k]=v;model.marks[id]=item;persist();paint();api.render()};
 $('#wkFav').onclick=()=>set('favorite',!item.favorite);$('#wkSeen').onclick=()=>set('seen',!item.seen);
 $('#wkRate').onchange=()=>set('rating',+$('#wkRate').value);
 $('#wkTrash').title='只影响 Wiki 展示，不删除网盘文件';
 $('#wkTrash').onclick=()=>{set('trash',!item.trash);closeModal();api.read()};
 $('#wkEdit').onclick=()=>{
  openModal(head('标签与译名')+'<h3>个人标签</h3><input id="editTags" maxlength="600" placeholder="用逗号分隔"><h3>中文标题</h3><textarea id="editZh" maxlength="1500"></textarea><div class="row actions"><button id="editSave" class="primary">保存</button>'+(!m.zh?button('singleZh','翻译公开标题'):'')+'</div>',true);
  $('#editTags').value=(item.tags||[]).join(', ');$('#editZh').value=m.zh;
  $('#editSave').onclick=()=>{
   const zh=$('#editZh').value.trim();
   item.tags=unique($('#editTags').value.split(/[,，]/).map(x=>x.trim()));model.marks[id]=item;persist();
   closeModal();if(zh&&zh!==m.zh)request('edit',zh,{mid:id});else api.read()
  };
  if($('#singleZh'))$('#singleZh').onclick=()=>{closeModal();request('one','',{mid:id})}
 }
 }
 paint();
 const tools=document.createElement('div');tools.className='row wkMore';
 tools.innerHTML=(r.code?button('codeCopy','复制番号')+button('codeDb','JavDB ↗'):'')+
  button('codeSource','原帖 ↗')+button('codeTrailer','预告片检索 ↗')+button('localLink','添加资源')+
  (r.links.length?button('linkCopy','复制链接')+button('community','社区反馈'):'');
 $('#modal').append(tools);
 const send=(k,v='',rid=0,confirmed=false)=>{if(!test)post('wikiTool',k,v,{mid:id,rid,confirmed})};
 for(const [key,action] of Object.entries({codeCopy:'copy',codeDb:'db',codeSource:'source',codeTrailer:'trailer'})){
  if($('#'+key))$('#'+key).onclick=()=>send(action)
 }
 $('#localLink').onclick=()=>{
  openModal(head('添加资源 · '+r.code)+'<p>只保存到本机。请核对番号并粘贴一条 ED2K 视频或磁力链接。</p><textarea id="resourceInput" maxlength="16384"></textarea><button id="resourceSave" class="primary">保存到本机</button>',true);
  $('#resourceSave').onclick=()=>{const raw=$('#resourceInput').value.trim();if(raw)send('add',raw)}
 };
 if($('#linkCopy'))$('#linkCopy').onclick=()=>send('link','',+$('#wkLink').value);
 if($('#community'))$('#community').onclick=()=>{
  const link=r.links[$('#wkLink').selectedIndex],share=link.source==='本机添加';
  openModal(head(share?'公开分享资源':'向公共池报告问题')+
  '<p>接收方为 ltx-pool.98t.workers.dev。将发送番号 '+e(r.code)+'、当前所选的完整资源链接'+(share?'、文件名和大小。公开后其他人可取得资源，请确认有分享权且不含私人参数。':'、问题说明及本机随机生成的匿名标识。')+'</p><p class="sensitive">'+e(link.name||link.type)+'</p>'+
  (!share?'<input id="reportDesc" maxlength="100" placeholder="问题说明（必填）">':'')+
  '<div class="row actions"><button id="publicOK" class="primary">'+(share?'确认公开分享':'确认发送反馈')+'</button><button id="publicCancel">取消</button></div>',true);
  $('#publicCancel').onclick=closeModal;
  $('#publicOK').onclick=()=>{const text=$('#reportDesc')?.value.trim()||'';if(!share&&!text)return;send(share?'share':'report',text,link.rid,true);closeModal()}
 };
 const fields=['studio','series','director','label'].filter(k=>m[k]);
 if(fields.length){
  const links=document.createElement('div');links.className='gChips wkRefs';
  links.innerHTML=fields.map(k=>'<button data-attr="'+k+'">'+types[k]+' · '+e(m[k])+'</button>').join('');
  links.onclick=ev=>{const k=ev.target.dataset.attr;if(k)select({kind:k,name:m[k]})};
  $('#modal .meta').after(links)
 }
 for(const b of modal.querySelectorAll('[data-wk]'))b.onclick=()=>select({kind:m.cast.includes(b.dataset.wk)?'cast':'actors',name:b.dataset.wk})
}
web.addEventListener('message',ev=>{
 const {op,data:d}=ev.data;
 if(op==='data'&&!personal){model={...defaults(),...JSON.parse(test?'{}':d.profile||'{}')};previous=model.resume;personal=true}
 if(op==='feedState'){notice=d;updateStatus()}
 if(op==='feedProgress'&&notice){notice.phase=d;updateStatus()}
 if(op==='facetOptions')options(d)
});
return {setup,preferences,active,table,badge,decorate,css,actor(kind,name){facets=[{kind,name}]},person:()=>facets.find(f=>['cast','actors'].includes(f.kind)),reset(){$('#wkMonth').value='';status='';facets=[];tag=''},isTable:()=>model.table,
 remember(){model.resume=current();persist()},filtered:()=>!!(status||tag),restore,manage,center}
})();
