(()=>{
'use strict';
const box=$('#tidy'),nav=$('#tidyNav');
const modes={
 clean:['规范命名','去掉明确的站点前缀并规范番号，保留分片、标题、后缀和扩展名。重名跳过，成功后可按文件 ID 撤回。'],
 undo:['恢复原名','仅恢复本批次中核验成功的改名。内容、路径或保护状态变化时不改动。'],
 conflict:['重名冲突','以下目标已存在或同批重名，全部跳过。可调整命名规则后重新扫描。'],
 exact:['完全重复','仅列出非空、大小和 SHA-1 相同的副本。分片、画质、字幕或版本标记不同则保留。'],
 version:['同番号对照','只读对照。不同内容和版本均保留，番号、大小和 LTX 标记不能证明文件重复。'],
 ads:['疑似广告','仅按名称和同目录线索筛出不超过 60 MiB 的短片，未分析画面。请检查后再回收。'],
 classify:['按类型归档','在范围内按视频、图片、音频、文档和压缩包归档。按需新建目录，其他类型留在原处。'],
 flat:['目录平铺','将下级文件移到所选目录。不会删除原目录。'],
 replace:['文字替换','按扫描前填写的文字替换文件全名，区分大小写，包含扩展名。'],
 empty:['空目录','只处理已扫描且为空的下级目录。回收前再次核对目录详情和列表。'],
 review:['保留与提醒','这里列出跳过的项目或某项规则未采用的原因。请留意其他类别可能仍有建议。']
};
const opName={move:'移动',rename:'改名',trash:'回收','':'保留'};
const brief=f=>f.folder?'目录':f.bytes<1048576?fmt(f.bytes)+' B':gb(f.bytes);
let scope=null,scanned=null,rows=[],mode='clean',chosen=new Set(),busy='',pending=false,offset=0,filterText='',excluded=new Map(),folders=null;
const size=60;
const picks=Object.fromEntries(Object.keys(modes).map(k=>[k,new Set()]));
chosen=picks[mode];
let carry=null;
const signature=r=>JSON.stringify([r.mode,r.item,r.action,r.reason,r.target,r.name,r.dest,r.keep,r.conflict]);
function receiveList(data){
 carry=null;
 if(data.continued){
  // IDs are stable across categories, row numbers are not. Require the same operation,
  // both paths and the same keeper before restoring a check mark.
  carry=new Set();
  for(const [k,ids] of Object.entries(picks))if(k!==mode){
   for(const i of ids)if(rows[i]?.mode===k)carry.add(signature(rows[i]))
  }
 }
 for(const set of Object.values(picks))set.clear();
 scanned=data;rows=[];offset=0;$('#tFilter').value=filterText=''
}
box.innerHTML='<div class="tLine tTitle"><div><div class="tKicker">115 LOCAL　/　ORGANIZE</div><h1>云端整理</h1></div><div class="stretch"></div><button id="tReturn" hidden>返回扫描</button><button id="tHistory">撤回改名</button><button id="tLogs">整理记录</button></div>'+
'<div class="tNotice"><b>会修改网盘原文件</b>　扫描和预览只读。输入「确认执行」并提交后，才会改名、移动或移入回收站。</div>'+
'<div class="tPanel"><div class="tLine"><span class="tNum">1</span><strong>扫描范围</strong><button id="tChoose" class="tScope">选择 115 目录</button><label>子目录深度 <select id="tDepth"><option value="0">仅当前层</option><option value="1">1 层</option><option value="3">3 层</option><option selected value="8">8 层</option><option value="16">16 层</option><option value="64">64 层</option></select></label><button id="tScan" class="tPrimary">开始扫描</button><button id="tStop" hidden>停止</button></div>'+
'<div class="tLine tOptions"><label><input type="checkbox" id="tProtect" checked> 保护星标</label><button id="tExclude">排除目录 · 0</button><button id="tMore">文字替换设置</button><div class="stretch"></div><span>只读扫描 · 本机规则 · 无需 AI</span></div>'+
'<div class="tLine" id="tReplaceBox" hidden><input id="tFind" placeholder="查找文字（含扩展名）" maxlength="100"><span>→</span><input id="tReplace" placeholder="替换为（留空即移除）" maxlength="100"><span>区分大小写</span></div></div>'+
'<div id="tAuditBar" class="tLine" hidden><span>上一次提交尚未核实，已暂停写入。</span><button id="tAudit">只读复核</button></div>'+
'<div id="tMsg" role="status" hidden></div><div id="tResults" hidden><div class="tLine"><span class="tNum">2</span><strong>分类清单</strong><span id="tStats"></span><div class="stretch"></div><button id="tExport">导出清单</button></div>'+
'<div id="tTabs"></div><div id="tHint"></div><div class="tLine" id="tBar"><input type="search" placeholder="搜索文件、路径或原因" id="tFilter"><button id="tPick">选中筛选结果</button><button id="tClear">清空本类</button><div class="stretch"></div><span id="tCount"></span><button id="tPreview" class="tPrimary">核对本类</button></div>'+
'<div id="tTable"></div><div class="tLine" id="tPaging"><button id="tPrev">上一页</button><span id="tPage"></span><button id="tNext">下一页</button></div></div>'+
'<div id="tIntro"><svg viewBox="0 0 64 64"><path d="M6 18q0-6 6-6h13l7 8h20q6 0 6 6v21q0 5-5 5H11q-5 0-5-5ZM23 35l6 6 13-14"/></svg><h3>先看清单，再决定整理哪些文件</h3><p>扫描只读取 115 文件信息。勾选建议后，再查看完整操作明细并确认执行。</p><p>扫描一次，可跨类别勾选、逐类确认。每次完成后自动更新其余清单。</p></div>';
function note(text){
 $('#tMsg').textContent=text;$('#tMsg').hidden=!text
}
function controls(){
 for(const id of ['tChoose','tDepth','tProtect','tMore','tFind','tReplace','tAudit','tExport','tExclude','tScan','tHistory','tReturn'])$('#'+id).disabled=!!busy;
 $('#tReturn').hidden=!scanned?.undo;box.querySelector('.tPanel').hidden=!!scanned?.undo;
 $('#tExport').hidden=!!scanned?.undo;
 $('#tScan').disabled=!!busy||!scope;$('#tExclude').disabled=!!busy||!scope;
 $('#tScan').textContent=scanned?'重新扫描':'开始扫描';
 $('#tStop').hidden=!['tidyScan','tidyApply','tidyBrowse','tidyUndo'].includes(busy);
 if(scanned?.undo)$('#tReturn').after($('#tStop'));else $('#tScan').after($('#tStop'));
 $('#tAuditBar').hidden=!pending;$('#tExclude').textContent='排除目录 · '+excluded.size;
 $('#tChoose').textContent=scope?.full||'选择 115 目录';$('#tChoose').title=scope?.full||'';
 $('#tResults').inert=!!busy;$('#tIntro').hidden=!!scanned||!!busy;$('#tResults').hidden=!scanned||scanned.count!=rows.length;
 count()
}
function reset(notify=true){
 scanned=null;rows=[];carry=null;for(const set of Object.values(picks))set.clear();filterText='';$('#tFilter').value='';offset=0;
 $('#tTable').innerHTML='';note('');controls();if(notify&&!test)post('tidyReset')
}
function send(op,key='',arg=''){
 if(busy||test&&!['tidyBrowse','tidyScan','tidyPlan','tidyApply','tidyHistory','tidyUndo'].includes(op))return;
 busy=op;controls();note(({tidyHistory:'正在读取改名记录…',tidyUndo:'正在核对文件 ID 和原名…',tidyScan:'正在读取 115 目录…',tidyBrowse:'正在读取文件夹…',tidyPlan:'正在生成最终操作清单…',tidyApply:'正在核对所选文件…',tidyAudit:'正在读取最新状态…',tidyExport:'正在导出…'})[op]);post(op,key,arg)
}
function open(){
 closeModal();page.hidden=true;box.hidden=false;nav.classList.add('active');document.body.classList.add('tidyOpen');$('#back').disabled=false;
 if(!test)post('tidyStatus');controls()
}
function leave(){
 if(box.hidden)return;
 if($('#tDialog'))closeModal();
 box.hidden=true;page.hidden=false;nav.classList.remove('active');document.body.classList.remove('tidyOpen');$('#back').disabled=!back.length;draw(true)
}
nav.onclick=open;
for(const s of ['#back','#nav','#wikiNav','#cloudNav','#search'])$(s).addEventListener('click',ev=>{
 if(box.hidden)return;
 if(s=='#back'){ev.stopImmediatePropagation();if(!modal.hidden){closeModal();return}}
 leave()
},true);
search.addEventListener('focus',leave);
window.addEventListener('keydown',ev=>{
 if(box.hidden)return;
 if(ev.key=='Escape'&&modal.hidden){ev.stopImmediatePropagation();leave()}
 if(ev.key=='Backspace'&&ev.target.tagName!='INPUT')ev.stopImmediatePropagation()
},true);
function browse(id,exclude=false){
 folders={exclude,id};closeModal();send('tidyBrowse',id)
}
function dirs({root,list}){
 if(box.hidden||folders?.id!==root.id)return;
 const exclude=folders.exclude;
 const paint=()=>{
 openModal(head(exclude?'排除目录':'选择扫描目录')+'<div id="tDialog"><div class="tLine">'+(root.id!==(exclude?scope.id:'0')?'<button id="tUp">上一级</button>':'')+'<b class="tPath">'+e(root.full)+'</b></div><p>'+(exclude?'勾选后会跳过整个子目录。':'点击文件夹进入下一级，或选用当前目录。')+'</p>'+
 '<div class="tDirs">'+(list.map((f,i)=>'<div class="tLine">'+(exclude?'<input title="排除此目录" type="checkbox" data-skip="'+i+'" '+(excluded.has(f.id)?'checked':'')+'>':'')+'<button data-dir="'+i+'"><span>▸</span>'+e(f.name)+(f.star?' ★':'')+'</button></div>').join('')||'<p>没有下级文件夹</p>')+'</div>'+
 (exclude?'<p id="tSkipped">'+e([...excluded.values()].join('、'))+'</p>':'')+'<div class="tLine">'+(exclude?'<button id="tNone">清空排除</button>':'')+'<div class="stretch"></div><button class="tPrimary" id="tUse">'+(exclude?'完成':root.id=='0'?'选择整个 115 根目录':'选择当前目录')+'</button></div></div>',true);
 if($('#tUp'))$('#tUp').onclick=()=>browse(root.parent,exclude);
 $('#tDialog').onclick=ev=>{
  const btn=ev.target.closest('[data-dir]');if(btn)browse(list[btn.dataset.dir].id,exclude);
 };
 $('#tDialog').onchange=ev=>{
  const f=list[ev.target.dataset.skip];if(!f)return;
  if(ev.target.checked)excluded.set(f.id,f.full);else excluded.delete(f.id);
  reset();$('#tSkipped').textContent=[...excluded.values()].join('、')
 };
 if($('#tNone'))$('#tNone').onclick=()=>{excluded.clear();reset();paint()};
 $('#tUse').onclick=()=>{if(!exclude){scope=root;excluded.clear();reset()}closeModal()};
 };paint()
}
$('#tChoose').onclick=()=>browse('0');$('#tExclude').onclick=()=>browse(scope.id,true);
$('#tMore').onclick=()=>$('#tReplaceBox').hidden=!$('#tReplaceBox').hidden;
for(const id of ['tDepth','tProtect','tFind','tReplace'])$('#'+id).oninput=()=>reset();
$('#tScan').onclick=()=>{
 if(!scope)return;
 reset();send('tidyScan',scope.id,JSON.stringify({depth:+$('#tDepth').value,protect:$('#tProtect').checked,find:$('#tFind').value,replace:$('#tReplace').value,exclude:[...excluded.keys()]}))
};
$('#tLogs').onclick=()=>post('tidyLogs');$('#tAudit').onclick=()=>send('tidyAudit');$('#tExport').onclick=()=>send('tidyExport');
$('#tHistory').onclick=()=>send('tidyHistory');
$('#tReturn').onclick=()=>reset();
function historyList(batches){
 if(box.hidden)return;
 openModal(head('撤回改名')+'<div id="tDialog"><p>只显示当前账号在本机核验成功、尚未撤回的改名。打开预览将清除当前扫描清单和勾选。</p>'+
 (batches.length?batches.map((b,i)=>'<div class="setting"><div class="stretch">'+e(b.folder)+'<small>'+e(new Date(b.time).toLocaleString())+' · '+fmt(b.count)+' 项</small></div><button data-batch="'+i+'">预览撤回</button></div>').join(''):'<p>暂无可撤回的改名。</p>')+'</div>',true);
 $('#tDialog').onclick=ev=>{
  const b=batches[ev.target.closest('[data-batch]')?.dataset.batch];if(!b||busy)return;
  closeModal();reset();send('tidyUndo',b.token)
 }
}
$('#tStop').onclick=()=>{post('tidyStop');note('已请求停止，将核实当前步骤后结束。')};
function count(){
 for(const b of $('#tTabs').children){
  const n=picks[b.dataset.tmode].size, badge=b.querySelector('.tPicked');
  badge.hidden=!n;badge.textContent=n?'已选 '+fmt(n):''
 }
 $('#tCount').textContent='本类已选 '+fmt(chosen.size)+' 项';
 $('#tPreview').disabled=!chosen.size||!!busy||pending;$('#tClear').disabled=!chosen.size
}
function summary(){
 const s=scanned;
 $('#tStats').textContent=(s.undo?'撤回预览 · ':'')+fmt(s.files)+' 个文件 · '+fmt(s.folders)+' 个目录'+(s.undo?'':' · 深度跳过 '+s.skipped+' · 无有效哈希 '+s.nohash);
 const counts=Object.fromEntries(Object.keys(modes).map(k=>[k,0]));
 for(const r of rows)counts[r.mode]++;
 const keys=s.undo?['undo','conflict','review']:Object.keys(modes).filter(k=>k!=='undo');
 if(carry?.size){
  for(const r of rows)if(r.action&&carry.delete(signature(r)))picks[r.mode].add(r.index)
 }
 const first=keys.find(k=>counts[k]);
 if(s.continued){
  const i=keys.indexOf(mode),others=keys.slice(i+1).concat(keys.slice(0,i));
  mode=others.find(k=>picks[k].size)||(counts[mode]?mode:others.find(k=>k!=='review'&&counts[k]))||first||mode
 }else mode=first||'clean';
 chosen=picks[mode];
 $('#tTabs').innerHTML=keys.map(k=>'<button data-tmode="'+k+'" class="'+(k==='conflict'&&counts[k]?'tWarning':'')+'">'+modes[k][0]+' <small>'+fmt(counts[k])+'</small><span class="tPicked" hidden></span></button>').join('');
 render()
}
function render(){
 $('#tTabs').querySelectorAll('button').forEach(b=>b.classList.toggle('active',b.dataset.tmode==mode));
 $('#tHint').textContent=modes[mode][1];
 const filtered=matches(),part=filtered.slice(offset,offset+size);
 const readonly=['version','conflict','review'].includes(mode);
 $('#tPick').disabled=readonly||!filtered.length;
 for(const id of ['tPick','tClear','tCount','tPreview'])$('#'+id).hidden=readonly;
 $('#tPreview').textContent=['clean','replace','undo'].includes(mode)?'预览改名':'核对本类';
 $('#tTable').innerHTML=part.length?'<div class="tRow tHeader"><input type="checkbox" id="tPageCheck" title="勾选本页" '+(readonly?'disabled':'')+'><span>文件与所在目录</span><span>建议与理由</span><span>'+(mode=='version'?'对照文件 · 同样保留':'目标或保留副本')+'</span></div>'+part.map(r=>
 '<label class="tRow"><input type="checkbox" data-trow="'+r.index+'" '+(r.action?'':'disabled ')+(chosen.has(r.index)?'checked':'')+'><div>'+file(r.item)+'</div><div>'+action(r)+'</div><div>'+target(r)+'</div></label>').join(''):'<div class="tNo">当前条件下没有建议</div>';
 $('#tPage').textContent=(offset/size+1)+' / '+Math.max(1,Math.ceil(filtered.length/size))+' 页 · '+fmt(filtered.length)+' 项';
 $('#tPrev').disabled=!offset;$('#tNext').disabled=offset+size>=filtered.length;$('#tPaging').hidden=!filtered.length;
 checkPage();count()
}
function checkPage(){
 const cb=$('#tPageCheck');if(!cb)return;
 const all=$('#tTable').querySelectorAll('[data-trow]'),n=$('#tTable').querySelectorAll('[data-trow]:checked').length;
 cb.checked=n===all.length;cb.indeterminate=n>0&&n<all.length
}
function file(f){return '<b title="'+e(f.sha||f.id)+'">'+e(f.name)+'</b><small>'+e(brief(f))+' · '+e(f.dir)+'</small>'}
function action(r){return '<strong class="'+(r.action=='trash'||r.conflict?'tDanger':'tBlue')+'">'+(r.conflict?modes[r.forMode][0]+' · 跳过':opName[r.action])+'</strong><small>'+e(r.reason)+'</small>'}
function target(r){return r.keep?'<span class="tKeep">保留　</span>'+file(r.keep):r.action=='trash'?'<span class="tDanger">115 回收站</span>':r.action||r.conflict?'<b>'+e(r.name)+'</b><small>'+(r.target.startsWith('@')?'新建　':'')+e(r.dest)+'</small>':'原位保留'}
function matches(){return rows.filter(r=>r.mode==mode&&(!filterText||[r.item.full,r.name,r.reason,r.dest,r.keep?.full].join(' ').toLowerCase().includes(filterText)))}
$('#tTabs').onclick=ev=>{
 const k=ev.target.closest('[data-tmode]')?.dataset.tmode;if(!k||k==mode)return;
 mode=k;chosen=picks[k];offset=0;$('#tFilter').value=filterText='';render()
};
$('#tFilter').oninput=ev=>{offset=0;filterText=ev.target.value.trim().toLowerCase();render()};
$('#tPick').onclick=()=>{for(const r of matches())if(r.action)chosen.add(r.index);render()};
$('#tClear').onclick=()=>{chosen.clear();render()};
$('#tTable').onchange=ev=>{
 const cb=ev.target;
 for(const t of cb.id=='tPageCheck'?$('#tTable').querySelectorAll('[data-trow]'):[cb]){
  if(t.disabled)continue;
  t.checked=cb.checked;if(t.checked)chosen.add(+t.dataset.trow);else chosen.delete(+t.dataset.trow)
 }
 checkPage();count()
};
for(const [id,dir] of [['tPrev',-1],['tNext',1]])$('#'+id).onclick=()=>{offset+=size*dir;render();$('#tBar').scrollIntoView()};
$('#tPreview').onclick=()=>send('tidyPlan',scanned.token,JSON.stringify([...chosen]));
function preview(p){
 if(box.hidden||!scanned)return;
 const selected=p.ids.map(i=>rows[i]);
 if(!selected.length||selected.length!=chosen.size||selected.some(r=>!r||!chosen.has(r.index)||r.mode!=mode))return;
 const bytes=selected.reduce((v,r)=>v+(r.action=='trash'?r.item.bytes:0),0);
 const warn=p.trash?'将 '+p.trash+' 项移至 115 回收站（'+gb(bytes)+'），不会清空回收站。':'';
 const skipped=rows.filter(r=>r.conflict&&r.forMode===mode);
 const paths=r=>'<div class="tPaths"><small>ID '+e(r.item.id)+'</small><div>'+e(r.item.full)+'</div><div><b>→ </b>'+e(r.dest.replace(/\/$/,'')+'/'+r.name)+'</div></div>';
 openModal(head('确认整理 · '+modes[mode][0])+'<div id="tDialog"><b class="tPath">'+e(p.scope.full)+'</b><p>'+(scanned.undo?'按文件 ID 恢复原名':p.options.depth+' 层 · '+(p.options.protect?'保护星标':'未开启星标保护')+' · 排除 '+p.options.exclude.length+' 个目录')+' · '+selected.length+' 项，共 '+p.count+' 步</p>'+
 '<div class="tLine">新建 '+p.create.length+'　改名 '+p.rename+'　移动 '+p.move+'　回收 '+p.trash+'</div>'+
 (p.create.length?'<p>新建目录　'+e(p.create.join('、'))+'</p>':'')+'<p>'+e(modes[mode][1])+'</p><div class="tDanger">'+warn+'</div>'+
 (skipped.length?'<details class="tDanger"><summary>本类重名已跳过 '+skipped.length+' 项，展开查看</summary>'+skipped.map(paths).join('')+'</details>':'')+
 (p.rename?'<b>原路径 → 新路径</b>':'')+
 '<div id="tConfirmList">'+selected.map(r=>r.action=='rename'?paths(r):'<div class="tDetail"><div>'+file(r.item)+'<small>ID '+e(r.item.id)+'</small></div><div>'+action(r)+'</div><div>'+target(r)+(r.keep?'<small>ID '+e(r.keep.id)+'</small>':'')+'</div></div>').join('')+'</div>'+
 '<div class="tDanger">提交后会修改 115 网盘原文件。</div>'+
 '<p>清单校验码 '+e(p.digest.slice(0,12))+' · 有效至 '+e(new Date(p.expires).toLocaleString())+'</p><div class="tLine"><input id="tPhrase" placeholder="输入「确认执行」" autocomplete="off"><div class="stretch"></div><button id="tCancel">返回</button><button class="tPrimary" id="tApply" disabled>确认执行 '+p.count+' 步</button></div></div>');
 $('#tCancel').onclick=closeModal;
 $('#tPhrase').oninput=()=>$('#tApply').disabled=$('#tPhrase').value!='确认执行'||pending;
 $('#tApply').onclick=()=>{
  if($('#tPhrase').value!='确认执行'||busy||pending)return;
  closeModal();send('tidyApply',p.digest,'确认执行');box.scrollTop=0
 }
}
web.addEventListener('message',ev=>{
 const {op,data}=ev.data;
 if(op=='tidyStatus'){pending=data;controls()}
 if(op=='tidyProgress')note(data);
 if(op=='tidyDirs')dirs(data);
 if(op=='tidyHistory')historyList(data);
 if(op=='tidyList')receiveList(data);
 if(op=='tidyRows')rows.push(...data);
 if(op=='tidyPreview')preview(data);
 if(op=='tidyEnd'){
  const was=busy;busy='';pending=data.pending;
  if(data.reset)reset(false);
  const updated=was=='tidyApply'&&!!carry&&scanned?.continued;
  if((was=='tidyScan'||was=='tidyUndo'||updated)&&scanned&&rows.length===scanned.count)summary();
  let text=data.message||'';
  if(updated&&carry.size)text+=' 另有 '+fmt(carry.size)+' 项建议已变化或消失，已取消勾选。';
  carry=null;
  note(text);controls();
  if(data.conflicts?.length){
   const details=document.createElement('details');const label=document.createElement('summary');
   label.textContent='执行前发现重名，已跳过 '+data.conflicts.length+' 项';details.append(label);
   for(const path of data.conflicts){const line=document.createElement('div');line.textContent=path;details.append(line)}
   $('#tMsg').hidden=false;$('#tMsg').append(details)
  }
  if(data.reset||updated){
   box.scrollTop=0;
   const b=document.createElement('button');b.textContent='返回片库';b.onclick=leave;$('#tMsg').append('　建议返回片库进行只读同步。',b)
  }
  if(box.hidden&&data.message)toast(data.message)
 }
});
if(test)window.tidyUITest=async()=>{
 const wait=async check=>{for(let i=0;i<140;i++){if(check()&&!busy)return;await new Promise(resolve=>setTimeout(resolve,22))}throw Error("整理测试超时 "+$('#tMsg').textContent)};
 nav.click();$('#tChoose').click();await wait(()=>$('[data-dir]'));$('[data-dir]').click();
 await wait(()=>$('#tUse')&&folders.id=='1');$('#tUse').click();$('#tScan').click();
 await wait(()=>scanned&&$('#tTabs button'));$('[data-tmode="version"]').click();
 const initial=$('#tPreview').hidden&&$('#tPick').disabled&&box.scrollWidth<=box.clientWidth&&$('#tTable').querySelectorAll('[data-trow]:disabled').length==5&&getComputedStyle($('#sync')).display=='none';
 $('[data-tmode="conflict"]').click();
 const skipped=$('#tPick').disabled&&$('#tTable').textContent.includes('日落.mp4')&&$('[data-trow]').disabled;
 $('[data-tmode="clean"]').click();$('[data-trow]').click();const picked=!$('#tPreview').disabled&&skipped;
 $('#tPreview').click();await wait(()=>$('#tConfirmList'));
 const guard=$('#tApply').disabled&&$('#tConfirmList').textContent.includes('→ /演示目录/春日旅行 下集.mp4')&&$('#tConfirmList').textContent.includes('ID 9')&&!!$('#tDialog details')&&!$('#tConfirmList').textContent.includes('日落');
 $('#tPhrase').value='确认执行';$('#tPhrase').oninput();const ok=!$('#tApply').disabled;
 closeModal();
 if(location.search.includes('tidy=1')){box.scrollTop=0;return initial&&picked&&guard&&ok}
 const token=scanned.token;
 const tab=k=>$('[data-tmode="'+k+'"]').click();
 tab('exact');$('#tPick').click();const allExact=chosen.size;
 tab('clean');$('#tPick').click();tab('exact');
 const remembered=chosen.size===allExact&&allExact===2;
 tab('clean');$('#tPreview').click();await wait(()=>$('#tConfirmList'));
 const confirm=()=>{$('#tPhrase').value='确认执行';$('#tPhrase').oninput();$('#tApply').click()};
 confirm();await wait(()=>scanned?.token!==token&&scanned?.continued);
 const refreshed=mode==='exact'&&chosen.size===1&&rows.some(r=>r.mode==='exact'&&r.keep?.name==='春日旅行 下集.mp4')&&!rows.some(r=>r.mode==='clean');
 const second=scanned.token;
 $('#tPick').click();$('#tPreview').click();await wait(()=>$('#tConfirmList'));
 const renewed=$('#tApply').disabled&&$('#tConfirmList').textContent.includes('春日旅行 下集.mp4')&&!$('#tConfirmList').textContent.includes('demo.com');
 confirm();await wait(()=>scanned?.token!==second&&scanned?.continued);
 const remaining=rows.every(r=>r.mode!=='exact'&&r.item.id!=='7'&&r.item.id!=='90')&&picks.version.size===0;
 $('#tHistory').click();await wait(()=>$('[data-batch]'));$('[data-batch]').click();await wait(()=>scanned?.undo);
 $('#tPick').click();$('#tPreview').click();await wait(()=>$('#tConfirmList'));
 const reverse=mode==='undo'&&$('#tApply').disabled&&$('#tConfirmList').textContent.includes('→ /演示目录/[demo.com]春日旅行 下集.mp4');
 confirm();await wait(()=>!scanned);
 const done=$('#tMsg').textContent.includes('撤回 1 项');
 scope=null;reset(false);leave();
 const checks={initial,picked,guard,ok,remembered,refreshed,renewed,remaining,reverse,done,hidden:box.hidden};
 for(const [key,value] of Object.entries(checks))if(!value)throw Error('整理测试未通过 '+key);
 return true
};
controls()
})();
