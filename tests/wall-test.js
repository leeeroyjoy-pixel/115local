// Invoked only by the comparison harness, inside --ui-test.
async function wallTest(){
 const info={ready:Date.now(),count:results.length};
 try{
  const assert=(ok,name)=>{if(!ok)throw new Error(name)};
  const marks=[];
  go('all',{},false);
  for(let i=0;i<12;i++){
   const begin=performance.now();
   for(const term of ['','MIRD','4K','LT','']){
    search.value=term;filter();
    if(i===0)marks.push(results.length)
   }
   (info.samples??=[]).push(performance.now()-begin)
  }
  info.matches=marks;
  if(typeof progressEntry==='function'){
   const m=results[0],id=m.files[0].id,tile=wall.firstElementChild;
   progressEntry({id,entry:{at:100,time:30,duration:100}});
   assert(tile===wall.firstElementChild&&tile.querySelector('.bar').style.width==='30%','progress patch');
   resetHistory({});
   assert(!wall.querySelector('.bar'),'clear progress');
   progressEntry({id,entry:{at:100,time:30,duration:100}});
   go('watch',{},false);
   assert(results.length===1&&results[0]===m,'watch');
   progressEntry({id,entry:{at:101,time:100,duration:100}});
   assert(!results.length,'completed');
   resetHistory({});
   go('all',{},false);
   const unknown=list.find(x=>!x.meta&&!x.custom);
   const count=navCount.wall;
   updateCard({movie:{key:unknown.key,custom:true},coverOnly:true});
   assert(navCount.wall===count+1,'cover added');
   updateCard({movie:{key:unknown.key,custom:false},coverOnly:true});
   assert(navCount.wall===count,'cover reset');
   updateCard({movie:{key:unknown.key,meta:{title:'NewTitleABCxyz',cast:['DemoActor'],tags:['DemoTest']}}});
   search.value='newtitleabcxyz';filter();
   assert(results.length===1&&results[0]===unknown&&actors.some(x=>x.name==='DemoActor'),'metadata patch');
   go('wall',{tag:{names:['DemoTest'],join:'all'}},false);
   assert(results.length===1&&results[0]===unknown,'tags');
   info.delta=true
  }
 }catch(e){info.error=e.message}
 post('tested','',JSON.stringify(info))
}
