'use strict';
const Genres=(()=>{
 const dialog=document.createElement('dialog');
 dialog.id='genrePicker';dialog.setAttribute('aria-labelledby','gTitle');
 dialog.innerHTML='<div class="gHead"><h2 id="gTitle">类型标签</h2><span class="stretch"></span><select id="gLanguage" title="标签显示语言，电影墙和 Wiki 共用" aria-label="标签显示语言"><option value="auto">跟随系统</option><option value="zh">简体中文</option><option value="tw">繁體中文</option><option value="en">English</option><option value="ja">日本語 · 原文</option></select><button id="gCancel" aria-label="取消">'+ic('close')+'</button></div>'+
  '<div class="gTools"><label>'+ic('search')+'<input type="search" id="gQuery" placeholder="搜索译名或原文" autocomplete="off" aria-label="查找标签"></label>'+
  '<div id="gJoin"><button data-rule="any">匹配任一</button><button data-rule="all">全部符合</button></div></div>'+
  '<div id="gChosen" class="gChips"></div><div id="gSummary"></div><div id="gOptions"></div>'+
  '<div class="gFoot"><button id="gClear">清空已选</button><span class="stretch"></span><button id="gBack">取消</button><button id="gApply" class="primary">应用</button></div>';
 document.body.append(dialog);
 const input=$('#gQuery'),items=$('#gOptions');
 let selected,rule,choices,commit,origin;
 const language=$('#gLanguage');
 const languages={zh:'简体中文',tw:'繁體中文',en:'English',ja:'日本語'};
 function systemLanguage(locale=state.uiLanguage||navigator.language||'zh-CN'){
  const tag=locale.toLowerCase().replaceAll('_','-');
  if(/^zh-(hant|hk|mo|tw)/.test(tag))return 'tw';
  if(tag.startsWith('zh'))return 'zh';
  return tag.startsWith('ja')?'ja':'en'
 }
 function current(){return Object.hasOwn(languages,settings.tagLang)?settings.tagLang:systemLanguage()}
 function translation(n){return tagLabels.get(n.trim().normalize('NFKC'))}
 function label(n,lang=current()){
  const index={zh:0,en:1,tw:2}[lang];
  return translation(n)?.[index]||n.trim()
 }
 function tip(n){const title=label(n);return title==n.trim()?title:title+' · '+n.trim()}
 function searchText(n){return [n,...(translation(n)||[])].join(' ').normalize('NFKC').toLowerCase()}
 language.onchange=()=>{
  settings.tagLang=language.value;save();display();
  for(const chip of document.querySelectorAll('[data-genre-label]')){
   const n=chip.dataset.genreLabel;chip.textContent=label(n)+' ×';chip.title=tip(n)
  }
 };
 function update(){
  for(const btn of $('#gJoin').children)btn.setAttribute('aria-pressed',btn.dataset.rule===rule);
  for(const btn of items.children)btn.setAttribute('aria-pressed',selected.has(btn.dataset.name));
  const chosen=$('#gChosen');
  chosen.innerHTML=[...selected].map(n=>'<button data-name="'+e(n)+'" title="'+e(tip(n))+'">'+e(label(n))+' ×</button>').join('');
  chosen.hidden=selected.size===0;
  $('#gClear').disabled=!selected.size;
  $('#gApply').textContent=selected.size?'应用 · '+fmt(selected.size):'应用';
  $('#gSummary').textContent=origin+' · '+fmt(items.children.length)+' 个标签　按作品数排序'
 }
 function display(){
  const term=input.value.trim().normalize('NFKC').toLowerCase();
  const filtered=choices.filter(c=>searchText(c.name).includes(term));
  items.innerHTML=filtered.map(c=>'<button data-name="'+e(c.name)+'" title="'+e(tip(c.name))+'"><span>'+e(label(c.name))+'</span><small>'+fmt(c.count)+'</small></button>').join('');
  items.scrollTop=0;update()
 }
 function show(title,options,current,callback){
  language.options[0].textContent='跟随系统 · '+languages[systemLanguage()];
  language.value=Object.hasOwn(languages,settings.tagLang)?settings.tagLang:'auto';
  origin=title;choices=options;commit=callback;input.value='';
  selected=new Set(current?.names||[]);rule=current?.join||'any';
  display();dialog.showModal();input.focus()
 }
 input.oninput=display;
 dialog.onkeydown=ev=>{
  ev.stopPropagation();
  if(ev.key==='Escape'){ev.preventDefault();dialog.close()}
  if(ev.key==='Enter'&&ev.target===input&&!ev.isComposing){ev.preventDefault();if(items.children.length===1)items.firstChild.click()}
 };
 dialog.onclick=ev=>{
  const b=ev.target.closest('button');if(!b)return;
  if(b.id==='gBack'||b.id==='gCancel'){dialog.close();return}
  if(b.id==='gApply'){
   const v=selected.size?{names:[...selected],join:rule}:null;
   dialog.close();commit(v);return
  }
  if(b.dataset.rule)rule=b.dataset.rule;
  if(b.dataset.name){
   const n=b.dataset.name;if(selected.has(n))selected.delete(n);else selected.add(n)
  }
  if(b.id==='gClear'){selected.clear();input.value='';display();return}
  update()
 };
 function chips(button,bar,v,change){
  const names=v?.names||[];
  button.textContent='类型标签'+(names.length?' · '+names.length:'');
  button.classList.toggle('gActive',!!names.length);
  bar.hidden=!names.length;
  bar.innerHTML=names.length?'<span>'+(names.length===1?'类型标签':v.join==='all'?'全部符合':'匹配任一')+'</span>'+
   names.map((n,i)=>'<button data-index="'+i+'" title="'+e(tip(n))+'" data-genre-label="'+e(n)+'">'+e(label(n))+' ×</button>').join('')+
   '<button class="gRemove">清空标签</button>':'';
  bar.onclick=ev=>{
   const b=ev.target.closest('button');if(!b)return;
   const next=b.dataset.index==null?[]:names.filter((_,i)=>i!==+b.dataset.index);
   change(next.length?{names:next,join:v.join}:null)
  }
 }
 function matches(tags,v){
  if(!v)return true;
  const values=(tags||[]).map(t=>t.trim());
  return v.names[v.join==='all'?'every':'some'](n=>values.includes(n))
 }
 function catalogue(list){
  const counts=new Map();
  for(const m of list)for(const t of new Set((m.meta?.tags||[]).map(x=>x.trim()).filter(Boolean)))counts.set(t,(counts.get(t)||0)+1);
  return Array.from(counts,([name,count])=>({name,count})).sort((a,b)=>b.count-a.count||byName(a.name,b.name))
 }
 return {show,chips,matches,catalogue,label,tip,searchText,systemLanguage}
})();
function genreUITest(){
 $('#libGenreBtn').click();
 const tags=libraryGenres.slice(0,2).map(c=>c.name);
 const prev=$('#gLanguage').value;
 const setLanguage=k=>{$('#gLanguage').value=k;$('#gLanguage').onchange()};
 const find=s=>{$('#gQuery').value=s;$('#gQuery').dispatchEvent(new Event('input'))};
 const sample='ハイビジョン';
 let localized=Genres.systemLanguage('zh-HK')==='tw'&&Genres.systemLanguage('zh-CN')==='zh'&&Genres.systemLanguage('ja-JP')==='ja'&&Genres.systemLanguage('en-US')==='en';
 for(const [lang,name] of [['zh','高清'],['tw','高畫質'],['en','HD'],['ja',sample]]){
  setLanguage(lang);find(name);
  const b=Array.from($('#gOptions').children).find(c=>c.dataset.name===sample);
  localized=localized&&b?.firstChild.textContent===name&&b?.title.includes(sample)
 }
 setLanguage('zh');find(sample);localized=localized&&$('#gOptions span')?.textContent==='高清';find('');
 $('#gOptions').children[0].click();$('#gOptions').children[1].click();
 $('#gApply').click();
 const any=results.length;
 localized=localized&&$('#libGenres button')?.dataset.genreLabel===tags[0]&&$('#libGenres button')?.textContent===Genres.label(tags[0])+' ×';
 let ok=results.every(m=>tags.some(n=>m.meta.tags.some(s=>s.trim()===n)));
 $('#libGenreBtn').click();
 setLanguage('en');localized=localized&&$('#gChosen button')?.textContent===Genres.label(tags[0])+' ×';setLanguage(prev);
 $('#gQuery').value=tags[0];$('#gQuery').dispatchEvent(new Event('input'));
 ok=ok&&$('#gOptions').children.length>0&&$('#gOptions').children.length<libraryGenres.length;
 $('#gJoin').lastChild.click();$('#gApply').click();
 const both=results.length;
 ok=ok&&both>0&&both<any&&results.every(m=>tags.every(n=>m.meta.tags.some(s=>s.trim()===n)));
 $('#libGenreBtn').click();$('#gClear').click();$('#gCancel').click();
 ok=ok&&results.length===both&&filters.tag.names.length===2;
 $('#libGenres button').click();ok=ok&&filters.tag.names.length===1;
 $('#libGenres .gRemove').click();
 return {localized:!!localized,system:state.uiLanguage,ok:!!ok&&!!localized&&!filters.tag&&$('#libGenres').hidden,any,both}
}
let libraryGenres=[];
function setLibraryGenres(value){
 if(value)filters.tag=value;else delete filters.tag;
 filter()
}
$('#libGenreBtn').onclick=()=>Genres.show('我的片库',libraryGenres,filters.tag,setLibraryGenres);
