function mount(ctx){
  var r = (ctx.container && ctx.container.querySelector) ? (ctx.container.querySelector('#app-root') || ctx.container) : ctx.container;
  var out = r.querySelector('#out');
  var input = r.querySelector('#cmd');
  var form = r.querySelector('#form');
  var busy = false, history = [], histIndex = 0;

  function append(kind, text){
    if(text==null || text==='') return;
    var line = document.createElement('div');
    line.className = 'term-line ' + kind;
    line.textContent = String(text).replace(/\s+$/, '');
    out.appendChild(line);
    while(out.children.length > 400) out.removeChild(out.firstChild);
    out.scrollTop = out.scrollHeight;
  }

  function run(){
    var command = (input.value || '').trim();
    if(!command || busy) return;
    busy = true;
    history.push(command); histIndex = history.length;
    append('cmd', '$ ' + command);
    input.value = '';
    ctx.post('sysCall', {op:'termExec', command:command}).then(function(x){
      if(!x || x.success === false){ append('err', (x && x.error) || 'The host refused the command.'); return; }
      var d = x.data || {};
      append('out', d.stdout);
      append('err', d.stderr);
      append(d.code === 0 ? 'ok' : 'fail', '[exit ' + d.code + ']');
    }).catch(function(e){
      append('err', String((e && e.message) || e));
    }).then(function(){
      busy = false;
      input.focus();
    });
  }

  r.querySelector('#go').addEventListener('click', run);
  input.addEventListener('keydown', function(e){
    if(e.key === 'ArrowUp' && history.length){ histIndex = Math.max(0, histIndex - 1); input.value = history[histIndex] || ''; e.preventDefault(); }
    else if(e.key === 'ArrowDown' && history.length){ histIndex = Math.min(history.length, histIndex + 1); input.value = history[histIndex] || ''; e.preventDefault(); }
    else if(e.key === 'Enter'){ e.preventDefault(); run(); }
    else if(e.key === 'l' && e.ctrlKey){ e.preventDefault(); out.innerHTML = ''; }
  });
  r.querySelector('#clear').addEventListener('click', function(){ out.innerHTML = ''; input.focus(); });
  input.focus();
}
