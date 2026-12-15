function mount(ctx){var r=ctx.container.querySelector&&ctx.container.querySelector('#app-root')||ctx.container,m=r.querySelector('#msg'),dt=r.querySelector('#dt');
function tick(){dt.textContent=new Date().toString();}setInterval(tick,1000);tick();
function send(op,extra){var p=Object.assign({op:op},extra||{});ctx.post('sysCall',p).then(function(x){m.textContent=x&&x.success===false?x.error:'Applied';});}
r.querySelector('#applyRes').addEventListener('click',function(){send('displaySet',{resolution:r.querySelector('#res').value});});
r.querySelector('#applyLang').addEventListener('click',function(){send('languageSet',{language:r.querySelector('#lang').value});});
function status(){
  ctx.post('sysCall',{op:'osStatus'}).then(function(x){
    if(!x||x.success===false)return;
    var d=x.data||{},b=d.battery||{},n=d.network||{};
    var net=r.querySelector('#net'),pwr=r.querySelector('#pwr');
    if(net)net.textContent=(n.online?'online':'offline')+(n.interface?' · '+n.interface:'')+(n.type?' · '+n.type:'')+(n.address?' · '+n.address:'')+(n.wifiSignal!=null?' · signal '+n.wifiSignal+'%':'');
    if(pwr)pwr.textContent=b.percent!=null?(b.percent+'% · '+b.state):'No battery reported';
  });
}
setInterval(status,30000);status();}