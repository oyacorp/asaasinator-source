function mount(ctx){var r=ctx.container.querySelector&&ctx.container.querySelector('#app-root')||ctx.container,m=r.querySelector('#msg'),dt=r.querySelector('#dt');
function tick(){dt.textContent=new Date().toString();}setInterval(tick,1000);tick();
function send(op,extra){var p=Object.assign({op:op},extra||{});ctx.post('sysCall',p).then(function(x){m.textContent=x&&x.success===false?x.error:'Applied';});}
r.querySelector('#applyRes').addEventListener('click',function(){send('displaySet',{resolution:r.querySelector('#res').value});});
r.querySelector('#applyLang').addEventListener('click',function(){send('languageSet',{language:r.querySelector('#lang').value});});}