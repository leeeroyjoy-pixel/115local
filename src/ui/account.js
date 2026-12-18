'use strict';
const Account=(()=>{
 const devices={mac:'Mac',windows:'Windows',linux:'Linux'};
 let device='linux',active='',refresh=false,seq=0;
 const authBtn=$('#login115');
 function stop(){
  refresh=false;
  if(active&&!test)post('cancelLogin',active);
  active=''
 }
 function start(){
  if(active&&!test){refresh=true;post('cancelLogin',active);return}
  active='qr'+(++seq);refresh=false;
  $('#qr').hidden=true;$('#qr').removeAttribute('src');
  $('#scanState').textContent='正在申请 '+devices[device]+' 端二维码…';
  $('#qrAgain').disabled=true;
  if(!test)post('login',active,device)
 }
 function open(){
  closeModal();
  openModal(head('扫码登录 115')+'<p>请选择授权端，再用 115 手机 App 扫码确认。</p>'+
   '<div id="devicePicker">'+Object.entries(devices).map(([k,v])=>'<button data-device="'+k+'">'+v+'</button>').join('')+'</div>'+
   '<div id="scanBox"><img id="qr" hidden alt="115 登录二维码"><div id="scanState" role="status"></div></div>'+
   '<div class="row" id="scanTools"><button id="qrAgain">'+ic('sync')+'刷新二维码</button><button id="qrClose">取消</button></div>'+
   '<p id="loginTip">同一授权端再次登录可能让旧设备下线。若要保留 Windows 客户端登录，建议选择 Linux。请勿分享二维码。</p>',true);
  const set=d=>{
   device=d;for(const b of $('#devicePicker').children)b.setAttribute('aria-pressed',String(b.dataset.device===device));
   start()
  };
  $('#devicePicker').onclick=ev=>{const d=ev.target.dataset.device;if(d&&d!==device)set(d)};
  $('#qrAgain').onclick=start;$('#qrClose').onclick=closeModal;set(device)
 }
 authBtn.onclick=open;
 web.addEventListener('message',ev=>{
  const {op,data:d}=ev.data;
  if(op==='data'){
   if(!active&&Object.hasOwn(devices,d.device))device=d.device;
   authBtn.innerHTML=ic('actors')+'115 登录<small>'+e(d.signed?devices[d.device]||'已授权':'扫码')+'</small>';
   authBtn.title=d.signed?'重新扫码或更换授权端':'扫码登录 115'
  }
  if(op!=='loginStatus'||active!==d.key||!$('#qr'))return;
  if(refresh){if(['error','done'].includes(d.status)){active='';start()}return}
  if(d.status==='done'){active='';closeModal();toast(d.content);return}
  if(d.status==='code'){
   $('#qr').src=d.content;$('#qr').hidden=false;$('#qrAgain').disabled=false;
   $('#scanState').textContent='请扫码 · '+devices[device]+' 授权';return
  }
  $('#scanState').textContent=d.content;
  if(d.status==='error'){active='';$('#qr').hidden=true;$('#qrAgain').disabled=false}
  if(d.status==='checking'){for(const b of $('#devicePicker').children)b.disabled=true;$('#qrAgain').disabled=true}
  if(d.status==='error')for(const b of $('#devicePicker').children)b.disabled=false
 });
 return {open,stop}
})();
