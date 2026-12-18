'use strict';
(()=>{
window.cloudDrafts=[];
const box=$('#cloud'),navBtn=$('#cloudNav');
box.innerHTML='<div class="topline"><div><div class="eyebrow">115 CLOUD</div><h1>云下载</h1></div><div class="quota" id="quota">读取配额中…</div></div>'+
 '<div class="tabs"><button id="draftTab">暂存清单 · 0</button><button class="active" id="newTab">批量添加</button><button id="tasksTab">下载任务</button></div>'+
 '<section id="inputArea"><div class="compose"><div id="draftPanel" hidden><div class="tools"><b>已选资源</b><span class="muted">仅保存在本机，确认提交后才会下载</span></div><div id="draftRows"></div></div><div class="tools" id="manualTools"><b>下载链接</b><div class="stretch"></div><span id="lineCount" class="muted"></span><button id="importTxt">导入 TXT</button><button id="clearTxt">清空输入</button></div>'+
 '<textarea spellcheck="false" id="links" placeholder="粘贴磁力链接、ED2K、HTTP 或 HTTPS 下载地址&#10;每行一条，最多 500 条。可混合输入。"></textarea>'+
 '<div class="picker"><label for="dest">保存到</label><select id="dest"></select><button id="browseDir">'+ic('folder')+' 浏览目录</button><div class="stretch"></div><button class="primary" id="review">'+ic('search')+' 检查链接</button></div><div hidden id="destList"></div></div>'+
 '<div class="statusline" id="note"></div><div id="pickBar" class="summary" hidden><input aria-label="选择全部可用链接" type="checkbox" id="checkAll"><span id="countChosen"></span><button id="recommended">恢复推荐</button><button id="retryLocal" hidden>重试未成功项</button><div class="stretch"></div><button id="submitCloud" class="primary">提交所选</button></div>'+
 '<div id="reviewRows"></div></section>'+
 '<section id="taskArea" hidden><div class="tools"><select id="statusFilter"><option value="">本页全部状态</option><option value="active">下载中</option><option value="done">已完成</option><option value="failed">失败</option><option value="paused">暂停</option></select>'+
 '<span class="muted" id="taskCount"></span><div class="stretch"></div><button id="retryTask">重试所选失败项</button><button id="refreshTasks">'+ic('sync')+' 刷新任务</button></div>'+
 '<div id="taskNote" class="statusline"></div><div id="remotes"></div><div class="paging"><button id="prevTasks">上一页</button><span id="taskPage"></span><button id="nextTasks">下一页</button></div></section>';
const input=$('#links'),dest=$('#dest'),pick=$('#pickBar'),rows=$('#reviewRows'),note=$('#note'),remote=$('#remotes');
let preview=null,remotePage=null,current=1,modeTasks=false,busy=false,reading=false,finished=false,initialized=false,retrying=false;
const send=(...a)=>{if(!test||a[0]==='cloudPreview'&&a[1]==='drafts')post(...a)};
const quota=d=>$('#quota').textContent=d.total?'剩余配额  '+fmt(d.quota)+' / '+fmt(d.total):'配额以 115 为准';
const setNote=s=>note.textContent=s;
let staged=false;
function drawDrafts(){
 const drafts=window.cloudDrafts;
 $('#draftTab').textContent='暂存清单 · '+drafts.length;
 $('#cloudNav small').textContent=drafts.length||'＋';
 $('#draftRows').innerHTML=drafts.map(d=>'<div class="draftRow"><b>'+e(d.code||d.type)+'</b><div class="sensitive"><strong>'+e(d.title||d.file)+'</strong><small>'+e(d.file||d.type)+'</small></div><span>'+e(d.type)+(d.size?' · '+gb(d.size):'')+'</span>'+(d.uncertain?'<span class="warn">待核实</span>':'<span class="muted">待提交</span>')+'<button data-remove="'+e(d.digest)+'" '+(busy?'disabled':'')+'>移除</button></div>').join('')||'<div class="blankTask">在 Wiki 作品详情点击「添加到云下载」，就能把多部影片放在这里。</div>';
 $('#draftPanel').hidden=!staged;$('#manualTools').hidden=input.hidden=staged;
 $('#draftTab').classList.toggle('active',staged&&!modeTasks);
 $('#newTab').classList.toggle('active',!staged&&!modeTasks);
 $('#review').innerHTML=ic('search')+(staged?'检查清单 ('+drafts.length+')':'检查链接');
 $('#review').disabled=busy||(staged?!drafts.length:!input.value.trim()||input.value.split(/\r?\n/).filter(x=>x.trim()).length>500);
}
$('#draftRows').onclick=ev=>{if(!busy&&ev.target.dataset.remove)post('draftRemove',ev.target.dataset.remove)};
function switchTab(tasks,draft=false){
 if(!tasks&&staged!==draft){
  if(busy)return toast('请等待当前检查或提交完成');
  staged=draft;
  if(staged){const usual=[...dest.options].find(x=>x.text==='/云下载');if(usual)dest.value=usual.value}
  reset()
 }
 modeTasks=tasks;$('#inputArea').hidden=tasks;$('#taskArea').hidden=!tasks;$('#newTab').classList.toggle('active',!tasks);$('#tasksTab').classList.toggle('active',tasks);
 drawDrafts();
 if(tasks&&!busy&&!reading&&!test)readPage(current);
 box.scrollTop=0;
}
function open(){
 closeModal();box.hidden=false;document.body.classList.add('cloudOpen');$('#page').hidden=true;navBtn.classList.add('active');$('#back').disabled=false;
 if(!initialized){initialized=true;send('cloudInit');reset()}
 if(!busy&&window.cloudDrafts.length)switchTab(false,true);
 else if(!busy&&!reading&&!test&&!staged)readPage(current);
 drawDrafts();
}
function leave(){
 if(box.hidden)return;
 box.hidden=true;document.body.classList.remove('cloudOpen');navBtn.classList.remove('active');$('#page').hidden=false;$('#back').disabled=!back.length;draw(true)
}
navBtn.onclick=open;
$('#tidyNav').addEventListener('click',leave,true);
$('#wikiNav').addEventListener('click',leave,true);
for(const s of ['#back','#nav','#search'])$(s).addEventListener('click',ev=>{if(!box.hidden){leave();if(s=='#back')ev.stopImmediatePropagation()}},true);
search.addEventListener('focus',leave);
window.addEventListener('keydown',ev=>{
 if(box.hidden)return;
 if(ev.key=='Escape'&&modal.hidden){ev.preventDefault();ev.stopImmediatePropagation();leave()}
 else if(ev.target===input){ev.stopImmediatePropagation()}
},true);
$('#draftTab').onclick=()=>switchTab(false,true);
$('#newTab').onclick=()=>switchTab(false);$('#tasksTab').onclick=()=>switchTab(true);
function readPage(n){
 if(reading||busy)return;reading=true;$('#taskNote').textContent='正在读取任务…';$('#refreshTasks').disabled=true;send('cloudPage',String(n));
}
function reset(){
 preview=null;finished=false;pick.hidden=true;$('#retryLocal').hidden=true;
 let n=input.value.split(/\r?\n/).filter(z=>z.trim()).length;$('#lineCount').textContent=n+' / 500 条';$('#review').disabled=busy||!n||n>500;
 setNote(n>500?'链接数量超出上限，请分批处理。':'按番号和分片核对本地片库。优先 LTX，同级选已知较大的文件，不删除已有文件。');
 rows.innerHTML='<div class="blankTask">'+ic('check')+'检查后可逐条调整，确认前不会提交下载任务。</div>';
 if(staged)setNote('先检查清单，再勾选要正式下载的资源。未选择、失败和结果未知的条目会保留。');
 drawDrafts();
}
function lock(v){
 busy=v;input.readOnly=v;for(const id of ['#importTxt','#clearTxt','#review','#recommended','#dest','#browseDir','#retryLocal','#checkAll','#retryTask'])$(id).disabled=v;
 $('#review').disabled=v||!input.value.trim();$('#submitCloud').disabled=v||finished;
 if(v)$('#destList').hidden=true;
 drawDrafts();
}
input.oninput=reset;
$('#importTxt').onclick=()=>{retrying=false;send('cloudFile')};$('#clearTxt').onclick=()=>{input.value='';reset();input.focus()};
$('#browseDir').onclick=()=>{if(!$('#destList').hidden){$('#destList').hidden=true;return}send('cloudFolders',dest.value||'0')};
dest.onchange=()=>{$('#destList').hidden=true;updateCount()};
function fillDir(d){
 const usual=d.items.find(f=>f.path=='/云下载')?.id||'';
 const id=[d.id,dest.value,usual].find(x=>x&&d.items.some(z=>z.id===x))||'';
 dest.innerHTML='<option value="">选择保存目录</option>'+d.items.map(z=>'<option value="'+e(z.id)+'">'+e(z.path)+'</option>').join('');
 dest.value=id;updateCount()
}
function tree({dir,children}){
 const folder=$('#destList');folder.hidden=false;
 const path=dir.path.split('/').slice(0,-1).join('/')||'/';
 const parent=[...dest.options].find(x=>x.text==path)?.value||'0';
 folder.innerHTML='<div class="tools"><button data-dir="0">根目录</button><button data-dir="'+e(parent)+'">上一级</button><span class="muted">'+e(dir.path)+'</span><div class="stretch"></div><button id="useDir" class="primary">选用当前目录</button></div>'+
 (children.length?children.map(c=>'<button data-dir="'+e(c.id)+'">'+ic('folder')+e(c.path.split('/').pop())+'</button>').join(''):'<p class="muted">此目录没有子目录</p>');
 folder.onclick=ev=>{const f=ev.target.closest('[data-dir]');if(f)send('cloudFolders',f.dataset.dir)};
 $('#useDir').onclick=()=>{dest.value=dir.id;folder.hidden=true;updateCount()};folder.scrollTop=0;
}
function check(){
 if((staged?!window.cloudDrafts.length:!input.value.trim())||busy)return;
 if(reading){setNote('正在读取列表，请稍候再检查。');return;}
 reset();lock(true);setNote('正在比对链接、片库与云端任务记录…');send('cloudPreview',staged?'drafts':'',staged?dest.value:input.value)
}
$('#review').onclick=check;
function selectedRows(){return [...rows.querySelectorAll('input:checked')].filter(el=>!el.disabled).map(x=>Number(x.value))}
function updateCount(){
 if(!preview)return;
 const ids=selectedRows(),n=ids.length,can=preview.rows.filter(r=>!r.locked).length;
 $('#countChosen').innerHTML='已选 <b class="count">'+n+'</b> / '+preview.rows.length+' 条';
 $('#checkAll').checked=n==can&&can>0;$('#checkAll').indeterminate=n>0&&n<can;
 $('#submitCloud').textContent='提交所选 ('+n+')';$('#submitCloud').disabled=!n||!dest.value||busy||finished;
}
function render(d){
 preview=d;finished=false;lock(false);quota(d);pick.hidden=false;
 rows.innerHTML='<div class="rowItem head"><span></span><span>封面</span><span>文件名与作品</span><span>类型</span><span>大小</span><span>检查结果</span></div>'+d.rows.map(r=>{
 const name=r.title||'未命名链接',hint=[r.code,r.part&&(/^[0-9]+$/.test(r.part)?'CD'+r.part:r.part),r.ltx&&'LTX',r.caption].filter(Boolean).join('  ·  ');
 return '<label class="rowItem" id="r'+r.id+'"><input type="checkbox" value="'+r.id+'" '+(r.locked?'disabled':'')+(r.chosen?' checked':'')+'><span class="artwork">'+(r.cover&&!test?'<img loading="lazy" src="/pic/preview/'+r.id+'?ticket='+e(d.ticket)+'" alt="">':ic('film'))+'</span><span class="name" title="'+e(name)+'">'+e(name)+'<br><small class="muted">'+e(hint||'第 '+r.id+' 行')+'</small></span><span class="muted">'+e(r.type||'—')+'</span><span class="muted">'+(r.size?gb(r.size):'—')+'</span><span class="explain">'+e(r.note)+'</span></label>'
 }).join('');
 setNote('已锁定 '+d.rows.filter(r=>r.locked).length+' 条重复或无效链接。未标明番号的链接只能按链接查重。');
 updateCount();pick.scrollIntoView({block:'nearest'});
}
rows.onchange=updateCount;
$('#checkAll').onchange=()=>{for(const el of rows.querySelectorAll('input:not(:disabled)'))el.checked=$('#checkAll').checked;updateCount()};
$('#recommended').onclick=()=>{for(const r of preview.rows)$('#r'+r.id+' input').checked=r.chosen;updateCount()};
$('#submitCloud').onclick=()=>{
 const ids=selectedRows(),v=dest.value,d=preview;if(!ids.length||!v||busy||finished)return;
 const existing=ids.filter(i=>d.rows[i-1].note.includes('片库已有')).length;
 openModal(head('确认添加 '+ids.length+' 个云下载任务')+'<p>保存到 115 网盘</p><div class="confirmPath">'+e(dest.selectedOptions[0].text)+'</div><p>提交可能消耗云下载配额。'+(existing?'已手动勾选 '+existing+' 项片库已有的版本。':'')+'下载完成后自动同步视频。取消提交只会停止尚未发送的链接。</p><br><div class="row"><button id="noAdd">返回检查</button><div class="stretch"></div><button class="primary" id="yesAdd">确认提交 '+ids.length+' 条</button></div>',true);
 $('#noAdd').onclick=closeModal;$('#yesAdd').onclick=()=>{
  if(busy||finished||d!==preview)return;closeModal();lock(true);
  for(const el of rows.querySelectorAll('input'))el.disabled=true;
  setNote('准备提交，点击顶部进度可停止后续任务。');send('cloudSubmit',d.ticket,v,{ids})
 }
};
$('#retryLocal').onclick=()=>{
 const all=input.value.split(/[\r\n]+/).map(x=>x.trim()).filter(Boolean);
 const ids=[...rows.querySelectorAll('.explain.failed,.explain.skipped')].map(x=>+x.closest('.rowItem').id.slice(1));
 if(!ids.length)return;
 input.value=ids.map(i=>all[i-1]).join('\n');reset();check();
};
function showTasks(d){
 remotePage=d;current=d.page;quota(d);
 const status=$('#statusFilter').value;const data=d.rows.filter(x=>!status||status==x.status);
 $('#taskCount').textContent='共 '+fmt(d.count)+' 条 · 本页显示 '+data.length+' 条';
 $('#taskPage').textContent=d.page+' / '+d.pages;$('#prevTasks').disabled=d.page<=1;$('#nextTasks').disabled=d.page>=d.pages;
 $('#taskNote').textContent='可勾选有原链接的失败任务，重新检查后再提交。';
 remote.innerHTML='<div class="rowItem remote head"><input type="checkbox" id="allFailed" title="选择本页可重试项"><span>任务名称</span><span>大小</span><span>进度</span><span>状态</span></div>'+data.map(t=>{
  const retry=t.status=='failed'&&t.canCopy;
  const pct=Math.round(t.percent*10)/10;
  return '<label class="rowItem remote"><input type="checkbox" value="'+e(t.hash)+'" '+(retry?'':'disabled')+'><div class="name" title="'+e(t.title)+'">'+e(t.title)+'</div><span class="muted">'+(+t.size?gb(+t.size):'—')+'</span><div><progress value="'+pct+'" max="100"></progress><span class="muted">'+pct+'% '+(+t.speed&&t.status=='active'?gb(+t.speed)+'/s':'')+'</span></div><span class="'+t.status+'">'+e(t.label)+'</span></label>'
 }).join('')+(data.length?'':'<div class="blankTask">此页暂无对应任务</div>');
 $('#allFailed').onchange=()=>{for(const elem of remote.querySelectorAll('label input:not(:disabled)'))elem.checked=$('#allFailed').checked;selectedFailed()};
 selectedFailed()
}
function selectedFailed(){
 const n=remote.querySelectorAll('label input:checked').length;
 $('#retryTask').textContent='重试所选失败项'+(n?' ('+n+')':'');$('#retryTask').disabled=!n||busy;
}
remote.onchange=selectedFailed;
$('#retryTask').onclick=()=>{
 const ids=[...remote.querySelectorAll('label input:checked')].map(el=>el.value);
 if(!ids.length)return;
 const stage=()=>{closeModal();retrying=true;send('cloudRetry','','',{ids})};
 if(input.value.trim()&&!finished){
  openModal(head('切换到失败任务')+'<p>将用所选的 '+ids.length+' 条失败链接替换输入框中的草稿，检查后才能提交。</p><br><div class="row"><button id="keepDraft">保留草稿</button><button id="loadFailed" class="primary">载入失败链接</button></div>',true);
  $('#keepDraft').onclick=closeModal;$('#loadFailed').onclick=stage;
 }else stage();
};
$('#refreshTasks').onclick=()=>readPage(current);$('#prevTasks').onclick=()=>readPage(current-1);$('#nextTasks').onclick=()=>readPage(current+1);
$('#statusFilter').onchange=()=>{if(remotePage)showTasks(remotePage)};
setInterval(()=>{if(!test&&!box.hidden&&modeTasks&&!busy&&!reading&&modal.hidden&&!remote.querySelector('label input:checked')&&$('#progress').hidden)readPage(current)},30000);
web.addEventListener('message',ev=>{
 const {op,data:d}=ev.data;
 if(op==='drafts'){
  window.cloudDrafts=d.items;drawDrafts();
  if(!test&&d.message)toast(d.message);
  if(staged&&!busy)reset();
 }
 if(op=='data'&&!box.hidden){$('#back').disabled=false;if(!busy)send('cloudInit')}
 if(op=='cloudText'){
  if(retrying){
   retrying=false;switchTab(false);input.value=d;
  }else input.value+=(input.value.trim()?'\n':'')+d;
  reset();input.focus();
 }
 if(op=='cloudDest')fillDir(d);
 if(op=='cloudChildren')tree(d);
 if(op=='cloudPage')showTasks(d);
 if(op=='cloudStatus'){quota(d);if(current==1&&modeTasks&&!remote.querySelector('label input:checked'))showTasks(d)}
 if(op=='cloudIdle'){reading=false;$('#refreshTasks').disabled=false;if(!remotePage){$('#taskNote').textContent='请在同步结束后刷新。';$('#quota').textContent='等待刷新'}}
 if(op=='cloudPlan')render(d);
 if(op=='cloudResult'&&preview?.ticket==d.ticket){
  const x=d.item,a=$('#r'+x.id+' .explain');a.textContent=x.message;a.className='explain '+x.state;
  if(x.state=='unknown')a.title='先查询任务列表，避免重复扣除配额'
 }
 if(op=='cloudDone'){
  finished=true;$('#retryLocal').hidden=staged||!rows.querySelector('.explain.failed,.explain.skipped');
  setNote('115 已接收 '+d.accepted+' / '+d.count+' 条。'+(rows.querySelector('.unknown')?'有提交结果未知项，请先查看下载任务。':'可在「下载任务」查看进度。'));
  toast('已接收 '+d.accepted+' 条任务')
 }
 if(op=='cloudEnd'){
  lock(false);if(finished){$('#recommended').disabled=$('#checkAll').disabled=true;$('#submitCloud').textContent='已提交';}
  else if(preview)updateCount();
 }
 if(op=='cloudFail'){retrying=false;
  setNote(d);$('#taskNote').textContent=d;toast(d);reading=false;$('#refreshTasks').disabled=false;
  if(!busy||$('#progress').hidden){lock(false);if(preview&&!finished)for(const r of preview.rows)$('#r'+r.id+' input').disabled=r.locked;updateCount()}
  if(!remotePage)$('#quota').textContent='暂未获取配额'
 }
});
if(test)window.cloudUITest=()=>{
 open();switchTab(false,false);fillDir({id:'',items:[{id:'0',path:'/'},{id:'123',path:'/云下载'}]});
 input.value='https://example.org/demo.mp4';reset();
 render({ticket:'local',quota:15,total:20,rows:[{id:1,type:'HTTPS',title:'Sample.mp4',code:'DEMO-123',part:'1',caption:'测试',chosen:true,ltx:true,note:'优先 LTX'},{id:2,title:'示例',type:'磁力',locked:true,note:'本批链接重复'}]});
 $('#submitCloud').click();let check=!!$('#yesAdd')&&selectedRows().length==1&&dest.value=='123';closeModal();
 showTasks({page:1,pages:2,count:105,total:20,quota:15,rows:[{hash:'1',status:'failed',label:'下载失败',percent:0,canCopy:true,title:'Sample'},{hash:'2',status:'done',label:'完成',percent:100,title:'Test'}]});
 $('#allFailed').click();check=check&&remote.querySelectorAll('label input:checked').length===1;if(!location.search.includes('cloud=1'))leave();return check;
};
})();
