$('#search').innerHTML=ic('search')+'<input type="search" id="q" placeholder="搜索番号、片名、演员或标签" autocomplete="off"><kbd>/</kbd>';
const search=$('#q');
for(const [id,icon,label] of [['back','back',''],['blur','eye',''],['sync','sync','同步片库'],['layout','layout',''],['filter','filter','筛选'],['settings','settings','设置'],['dice','dice','']])$('#'+id).innerHTML=ic(icon)+label;
$('#sort').innerHTML=opts(sorts);
$('#nav').onclick=ev=>{let n=ev.target.closest('[data-mode]');if(n)go(n.dataset.mode)};
$('#back').onclick=prev;$('#settings').onclick=settingsPage;
$('#sync').insertAdjacentHTML('beforeend','<small>只读</small>');
$('#sync').title='读取 115 文件清单，仅更新本地片库';
$('#sync').onclick=()=>post('sync');
$('#progress').onclick=()=>post('cancel');
$('#filter').onclick=()=>{buildFilters();$('#filters').hidden=!$('#filters').hidden;$('#filter').classList.toggle('open',!$('#filters').hidden);draw(true)};
$('#layout').onclick=()=>{settings.wide=!settings.wide;save();draw(true)};
function mosaicOptions(){
 const available=results.filter(m=>m.files?.length);
 let filtered=available.length>0&&(mode!=='wall'&&mode!=='all'||!!search.value.trim()||Object.values(filters).some(Boolean));
 let columns=[2,3,4].includes(settings.mosaicCols)?settings.mosaicCols:2;
 const tile=n=>'<button data-cols="'+n+'"><span class="mDiagram" style="grid-template-columns:repeat('+n+',1fr)">'+'<i></i>'.repeat(n*2)+'</span><b>'+n+' × 2</b><small>'+n*2+' 路视频</small></button>';
 openModal(head('随机多宫格')+'<div id="mPanel"><h3>选择布局</h3><div id="mLayouts">'+[2,3,4].map(tile).join('')+'</div>'+
 '<h3>随机范围</h3><div id="mRange"><button id="mAll">全部影片 <small>'+fmt(list.length)+'</small></button><button id="mFiltered">当前筛选 <small>'+fmt(available.length)+'</small></button></div>'+
 '<p id="mNote"></p><p>鼠标移到影片上可标记喜好、固定或切换声音。移到窗口顶部可「换一批」，只更换未固定的影片。多宫格不改动单片观看进度。</p>'+
 '<div class="row"><span class="stretch"></span><button class="primary" id="mOpen">开始随机播放</button></div></div>',true);
 function refresh(){
  const total=filtered?available.length:list.length,n=columns*2;
  for(const b of $('#mLayouts').children)b.setAttribute('aria-pressed',+b.dataset.cols===columns);
  $('#mAll').setAttribute('aria-pressed',!filtered);$('#mFiltered').setAttribute('aria-pressed',filtered);
  $('#mFiltered').disabled=!available.length;$('#mOpen').disabled=!total;
  $('#mNote').textContent=!total?'请先登录并同步片库。':total<=n?'当前有 '+total+' 部不同作品，将全部展示。若要换片，请扩大范围或减少格数。':'每屏随机播放 '+n+' 部不同作品，默认仅第一格有声。多路播放会增加带宽和解码负担。'
 }
 $('#mLayouts').onclick=ev=>{const b=ev.target.closest('button');if(b){columns=+b.dataset.cols;refresh()}};
 $('#mAll').onclick=()=>{filtered=false;refresh()};$('#mFiltered').onclick=()=>{filtered=true;refresh()};
 $('#mOpen').onclick=()=>{
  const keys=filtered?available.map(m=>m.key):[];
  settings.mosaicCols=columns;save();closeModal();
  post('mosaic','','',{columns,filtered,keys})
 };
 refresh()
}
$('#mosaic').onclick=mosaicOptions;
$('#dice').onclick=()=>{if(results.length)details(results[Math.floor(Math.random()*results.length)])};
$('#blur').onclick=()=>{settings.blur=!settings.blur;applySettings();save()};
$('#sort').onchange=()=>{if($('#sort').value=='shuffle'){sorted.delete('shuffle');list.forEach(x=>x.rand=Math.random())}settings.sort=$('#sort').value;save();filter()};
let resizeFrame;
function scheduleLayout(){cancelAnimationFrame(resizeFrame);resizeFrame=requestAnimationFrame(()=>draw(true))}
$('#size').oninput=()=>{settings.size=+$('#size').value;scheduleLayout()};$('#size').onchange=save;
$('#filters').onchange=ev=>{filters[ev.target.dataset.filter]=ev.target.value;filter()};
$('#subline').onclick=ev=>{const k=ev.target.dataset.unset;if(k){delete filters[k];setFilters();filter()}};
shade.onclick=closeModal;
modal.addEventListener('click',ev=>{
 const btn=ev.target.closest('button');if(!btn)return;
 const d=btn.dataset;
 if(d.actor){window.wikiActor(d.kind||'cast',d.actor);return}
 if(d.tag)go('all',{tag:{names:[d.tag.trim()],join:'any'}});
 if(d.related)details(list.find(x=>x.key==d.related));
 if(d.play)play(list.find(x=>x.key==selected),d.play);
 if(d.path)post('folder',selected,d.path);
 if(d.assign){post('assign',selected,$('#query').value.trim()+'|'+d.assign);toast('正在更新本地匹配…')}
 if(d.op){
  if(d.op==='login'){Account.open();return}
  if(d.op=='clearHistory'&&btn.textContent!='确认清空'){btn.textContent='确认清空';return}
  post(d.op,'',$('#month')?.value||'');
  closeModal()
 }
});
let debounce;
search.oninput=()=>{clearTimeout(debounce);debounce=setTimeout(()=>filter(),125)};
search.onkeydown=ev=>{if(ev.key=='Enter'&&mode=='wall'&&search.value.trim())go('all',filters,true,search.value)};
page.onscroll=()=>{cancelAnimationFrame(frame);frame=requestAnimationFrame(()=>draw())};
window.onresize=scheduleLayout;
window.onkeydown=ev=>{
 if(ev.key=='Escape'){if(!modal.hidden)closeModal();else if(search.value){search.value='';filter()}else prev();return}
 if(['INPUT','TEXTAREA','SELECT'].includes(ev.target.tagName))return;
 if(ev.key=='/'&&modal.hidden){ev.preventDefault();search.focus()}
 if(ev.key.toLowerCase()=='p')$('#blur').click();
 if(ev.key=='Backspace')prev()
};
let loaded=false;
web.addEventListener('message',ev=>{
 const {op,data}=ev.data;
 if(op=='data'){
  if(!loaded)$('#sort').value=JSON.parse(data.settings).sort||'recent';
  enrich(data);
  if(!loaded&&!test&&settings.auto&&data.signed)post('sync');
  loaded=true;
  if(test)setTimeout(uiTest,400)
 }
 if(op=='toast'||op=='error')toast(data);
 if(op=='history')resetHistory(data);
 if(op=='progressEntry')progressEntry(data);
 if(op=='card')updateCard(data);
 if(op=='reaction')updateReaction(data)
 if(op=='refresh'){cacheVer++;draw(true)}
 if(op=='progress'){
  $('#progress').hidden=!data;$('#progress').textContent=data+'  ×';$('#progress').title='取消任务';$('#sync').disabled=!!data;
 }
 if(op=='results'&&$('#answers'))$('#answers').innerHTML=data.map(m=>'<button class="answer" data-assign="'+m.mid+'">'+e(m.zh||m.title)+'<p>'+e(m.date)+'　'+e(m.studio)+'</p></button>').join('')||'<p>资料库暂无此番号，可在设置中更新资料或自行更换封面。</p>'
});
async function uiTest(){
 const info={};try{
 $('#mosaic').click();$('#mLayouts button:last-child').click();
 info.mosaic=$('#mLayouts').children.length===3&&$('#mLayouts button:last-child').getAttribute('aria-pressed')==='true'&&$('#mOpen').disabled===!list.length;
 if(list.length){$('#mFiltered').click();info.mosaic=info.mosaic&&$('#mFiltered').getAttribute('aria-pressed')==='true'}
 closeModal();
 if(!list.length){
  info.empty=!!$('#login115')&&!!$('#sync')&&!!$('#wikiNav')&&!!$('#cloudNav')&&!!$('#tidyNav');
  info.tidy=await window.tidyUITest();
  post('tested','',JSON.stringify(info));return
 }
 const checkImage=async url=>{const img=new Image();img.src=url;try{await img.decode();return [img.naturalWidth,img.naturalHeight]}catch{return null}};
 info.cover=await checkImage('/pic/thumb/'+encodeURIComponent(results[0].key));
 info.full=await checkImage('/pic/full/'+encodeURIComponent(results[0].key));
 info.faces=await Promise.all(actors.slice(0,8).map(a=>checkImage('/pic/actor/'+encodeURIComponent(a.name))));
 info.start=results.length;info.tiles=wall.children.length;go('all');info.all=results.length;
 const saved=state.reactions,key=results[0].key;
 state.reactions={};updateReaction({key,value:1});go('all',{status:'喜欢'},false);
 info.reactions=results.length===1&&results[0].key===key&&!!$('.badges .liked');
 details(results[0]);updateReaction({key,value:-1});
 info.reactions=info.reactions&&!results.length&&!!$('#movieReaction .disliked');
 go('all',{status:'不喜欢'},false);info.reactions=info.reactions&&results.length===1;
 updateReaction({key,value:0});info.reactions=info.reactions&&!results.length;
 state.reactions=saved;go('all',{},false);
 search.value='MIRD-270';filter();info.found=results.length;details(results[0]);info.files=modal.querySelectorAll('.file').length;closeModal();
 go('actors');info.actorCount=results.length;go('ltx');info.ltx=results.length;go('folders');info.dirs=results.length;go('unknown');info.manual=results.length;
 go('all',{mark:'4K'});info.fourK=results.length;settingsPage();info.settings=!!$('#auto');closeModal();go('wall');
 $('#login115').click();let platforms=true;
 for(const k of ['mac','windows','linux']){const b=$('[data-device="'+k+'"]');b.click();platforms=platforms&&b.getAttribute('aria-pressed')==='true'&&!!$('#qr')}
 closeModal();info.login=platforms;info.genres=genreUITest();info.tidy=await window.tidyUITest();
 if(location.search.includes("tidy=1")){post("tested","",JSON.stringify(info));return}
 if(!location.search.includes('cloud=1'))info.wiki=await window.wikiUITest();if(!location.search.includes("wiki=1"))info.cloud=window.cloudUITest();info.width=document.documentElement.clientWidth;info.scroll=page.scrollHeight;info.overflow=page.scrollWidth-page.clientWidth;
 document.querySelectorAll('.caption').forEach(x=>x.textContent='影片名称　·　作品信息');
 }catch(err){info.error=err.message}
 post('tested','',JSON.stringify(info))
}
window.onerror=(msg,src,line)=>{if(test)post('tested','',String(msg)+' line '+line)};
post('init')
