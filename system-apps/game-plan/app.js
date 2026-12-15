// SPDX-License-Identifier: AGPL-3.0-or-later
const GP_KEY = 'game-plan.workspace.v1';
const GP_LABEL = {moving:'Moving', blocked:'Blocked', review:'Needs you', done:'Done'};
const GP_ACCESS = {none:'No access', read:'Read snapshot', draft:'Read + propose'};
const GP_MAX = 48;
const GP_EMPTY = () => ({version:1, revision:0, projects:[]});
const gpId = () => globalThis.crypto && crypto.randomUUID ? crypto.randomUUID() : Date.now().toString(36)+'-'+Math.random().toString(36).slice(2,12);
const gpText = (x, n) => typeof x === 'string' ? x.trim().slice(0,n) : '';
function gpIsland(id) {
  let h=2166136261;
  for(const ch of id){h=Math.imul(h^ch.charCodeAt(0),16777619)>>>0;}
  const hue=(((h >>> 14) ^ h) >>> 0) % 360;
  const wobble=()=>{h=(Math.imul(h,1664525)+1013904223)>>>0;return (h>>>24)%10;};
  const outline=[[3,35],[9,15],[24,7],[43,6],[56,11],[75,6],[92,21],[97,40],[95,60],[91,77],[76,91],[53,88],[38,96],[18,84],[7,69],[3,52]];
  return {hue,points:outline.map(([x,y])=>`${x+(wobble()-4)*.55},${y+(wobble()-4)*.55}`).join(' ')};
}
function gpSearch(p,query){
  const text=x=>x.toLocaleLowerCase().includes(query);
  const project=text(p.name)||text(p.note)||p.links.some(l=>text(l.name));
  const tasks=p.tasks.filter(t=>query ? text(t.title) : !t.done);
  return {project,tasks};
}
function gpUrl(raw) {
  if (typeof raw !== 'string' || raw.length > 2048) return null;
  // Keep links navigable only. Do not accept query strings, fragments, userinfo,
  // encoded forms of common credential delimiters, or obvious secret path segments.
  if (!/^https:\/\//i.test(raw.trim()) || /[?#\\\s]|%(?:3f|23|40|5c|2f|25)/i.test(raw.trim())) return null;
  try {
    const u = new URL(raw.trim());
    if (u.protocol !== 'https:' || u.username || u.password || u.search || u.hash || !u.hostname) return null;
    if (u.pathname.split('/').some(x => /^(?:token[s]?|secret[s]?|api[-_]?key[s]?|password|magic[-_]?link)$/i.test(decodeURIComponent(x)) || /^(?:glpat-|gh[pousr]_|sk-|eyJ[A-Za-z0-9_-]{12,}\.)/.test(decodeURIComponent(x)))) return null;
    return u.href;
  } catch (_) { return null; }
}
function gpDecode(raw) {
  if (raw === null) return GP_EMPTY();
  const w = JSON.parse(raw);
  if (!w || w.version !== 1 || !Number.isInteger(w.revision) || w.revision < 0 || !Array.isArray(w.projects) || w.projects.length > GP_MAX) throw Error('Unsupported workspace');
  const whitelist = (arr, limit) => {
    if (!Array.isArray(arr) || arr.length > limit || arr.some(x=>!x || typeof x.id!=='string' || !/^[a-zA-Z0-9_-]{1,80}$/.test(x.id)) || new Set(arr.map(x=>x.id)).size!==arr.length) throw Error('Invalid workspace records');
    return arr;
  };
  return {version:1,revision:w.revision,projects:whitelist(w.projects,GP_MAX).map(p=>({
    id:p.id, name:gpText(p.name,70), note:gpText(p.note,240),
    state:Object.hasOwn(GP_LABEL,p.state)?p.state:'moving', access:Object.hasOwn(GP_ACCESS,p.access)?p.access:'none',
    dependency:gpText(p.dependency,80),
    tasks:whitelist(p.tasks,GP_MAX).map(t=>({id:t.id,title:gpText(t.title,140),done:t.done===true})),
    links:whitelist(p.links,12).map(l=>({id:l.id,name:gpText(l.name,60),url:gpUrl(l.url),share:l.share===true})).filter(l=>l.url)
  }))};
}
function gpBlocked(w,p){return w.projects.some(other=>other.id===p.dependency && other.state!=='done');}
function gpState(w,p){return p.state==='done'?'done':gpBlocked(w,p)?'blocked':p.state;}
function gpCycle(w,id,target){
  const seen=new Set([id]);
  while(target){if(seen.has(target))return true;seen.add(target);target=w.projects.find(p=>p.id===target)?.dependency||'';}
  return false;
}
function gpSnapshot(w,p){
  if (p.access==='none') throw Error('This project has no assistant access.');
  return {format:'game-plan-handoff',version:1,projectId:p.id,revision:w.revision,access:p.access,
    project:{name:p.name,note:p.note,state:gpState(w,p),waitingForDependency:gpBlocked(w,p),tasks:p.tasks.map(({id,title,done})=>({id,title,done})),links:p.links.filter(l=>l.share).map(({name,url})=>({name,url}))},
    allowedProposals:p.access==='draft'?['add-task','complete-task']:[]};
}
function gpProposal(raw,w,p){
  if (p.access!=='draft') throw Error('This project does not allow assistant proposals.');
  if (typeof raw!=='string' || !raw.trim() || raw.length>4096) throw Error('Paste one proposal, up to 4 KB.');
  let x;
  try{x=JSON.parse(raw);}catch(_){throw Error('Paste a valid JSON proposal.');}
  if (!x || Array.isArray(x) || x.format!=='game-plan-proposal' || x.version!==1 || x.projectId!==p.id) throw Error('This is not a proposal for this project.');
  if (x.revision!==w.revision) throw Error('This proposal is out of date. Share a fresh snapshot.');
  const keys=new Set(['format','version','projectId','revision','operation']);
  if (x.operation==='add-task') {
    keys.add('title');
    if (typeof x.title!=='string' || !x.title.trim() || x.title.trim().length>140) throw Error('Use a task title between 1 and 140 characters.');
    x.title=x.title.trim();
  } else if (x.operation==='complete-task') {
    keys.add('taskId');
    if (!p.tasks.some(t=>t.id===x.taskId && !t.done)) throw Error('That task is missing or already done.');
  } else { throw Error('Only adding or completing a task can be proposed.'); }
  if (Object.keys(x).some(k=>!keys.has(k))) throw Error('Unsupported proposal fields.');
  return x;
}
function gpDemo(){return [
  {id:'sample-atlas',name:'Field guide',note:'Prepare a first draft for review.',state:'moving',access:'draft',dependency:'',tasks:[{id:'sample-notes',title:'Collect field notes',done:true},{id:'sample-outline',title:'Draft the guide outline',done:false}],links:[{id:'sample-tool',name:'Example project homepage',url:'https://example.com/',share:false}]},
  {id:'sample-launch',name:'Trail launch',note:'Start once the field guide is done.',state:'moving',access:'none',dependency:'sample-atlas',tasks:[{id:'sample-trail',title:'Write the launch checklist',done:false}],links:[]},
  {id:'sample-studio',name:'Signal studio',note:'Choose a direction for the next pass.',state:'review',access:'none',dependency:'',tasks:[{id:'sample-direction',title:'Pick one of the two directions',done:false}],links:[]},
  {id:'sample-base',name:'Base camp',note:'The initial setup is complete.',state:'done',access:'none',dependency:'',tasks:[{id:'sample-setup',title:'Set up the project',done:true}],links:[]}
];}
function mount(ctx){
  const r=ctx.container.querySelector('#app-root')||ctx.container, doc=r.ownerDocument, win=doc.defaultView;
  const q=s=>r.querySelector(s), map=q('#gp-map'), detail=q('#gp-detail'), dialog=q('#gp-dialog'), dialogContent=q('#gp-dialog-content');
  const routes=q('.gp-routes'), atlas=q('.gp-atlas'), status=q('#gp-status');
  let w=GP_EMPTY(), selected='', loaded=false, saving=false, mode='', focusBack=null, scope='', proposal=null, pendingFocus='';
  const svgNs='http://www.w3.org/2000/svg';
  function el(tag,cl,text){const n=doc.createElement(tag);if(cl)n.className=cl;if(text!=null)n.textContent=text;return n;}
  function button(text,action,opt={}){const b=el('button',opt.cls,text);b.type='button';b.dataset.action=action;if(opt.id)b.dataset.id=opt.id;if(opt.label)b.setAttribute('aria-label',opt.label);return b;}
  function flag(state,text){const s=el('span','gp-flag',text||GP_LABEL[state]);s.dataset.state=state;return s;}
  function find(id=selected){return w.projects.find(p=>p.id===id);}
  function announce(msg,err){status.textContent=msg;status.hidden=!msg;status.dataset.error=String(!!err);}
  function error(msg){const e=q('#gp-error');if(e)e.textContent=msg;else announce(msg,true);}
  function saveBusy(busy){saving=busy;q('.gp-layout').setAttribute('aria-busy',String(!loaded||busy));}
  async function commit(mutate, message){
    if (!loaded||saving)return false;
    saveBusy(true);
    try{
      const raw=await ctx.storage.get(GP_KEY);
      const newest=gpDecode(raw);
      if (newest.revision!==w.revision){w=newest;render();throw Error('The workspace changed in another window. Review the latest version and try again.');}
      const next=gpDecode(JSON.stringify(w));
      mutate(next);
      next.revision++;
      const data=JSON.stringify(next);
      if(new TextEncoder().encode(data).length>250000)throw Error('This workspace is full. Remove unused items before adding more.');
      if(await ctx.storage.set(GP_KEY,data)!==true)throw Error('Game Plan could not save. Try again.');
      w=next; render(); if(message)announce(message); return true;
    }catch(e){error(e.message||'Game Plan could not save.');return false;}finally{saveBusy(false);}
  }
  function drawRoutes(){
    if (!r.isConnected) return;
    const a=atlas.getBoundingClientRect();
    routes.setAttribute('viewBox',`0 0 ${Math.max(a.width,1)} ${Math.max(a.height,1)}`);
    routes.replaceChildren();
    const boxes=new Map(Array.from(map.querySelectorAll('.gp-node')).map(b=>[b.dataset.id,b.getBoundingClientRect()]));
    w.projects.forEach(p=>{
      const source=boxes.get(p.dependency), dest=boxes.get(p.id);
      if(!source||!dest)return;
      const x1=source.left+source.width/2-a.left,x2=dest.left+dest.width/2-a.left;
      const y1=source.top+source.height/2-a.top,y2=dest.top+dest.height/2-a.top;
      const path=doc.createElementNS(svgNs,'path');
      path.setAttribute('d',`M${x1},${y1} C${(x1+x2)/2},${y1} ${(x1+x2)/2},${y2} ${x2},${y2}`);
      if(gpBlocked(w,p))path.setAttribute('class','is-blocked');
      routes.append(path);
    });
  }
  if(win.ResizeObserver)new win.ResizeObserver(drawRoutes).observe(atlas);
  function render(){
    if(!find())selected=w.projects[0]?.id||'';
    const counts=q('#gp-counts');counts.replaceChildren();
    for(const [state,label] of Object.entries(GP_LABEL)){
      const n=w.projects.filter(p=>gpState(w,p)===state).length;
      if(n)counts.append(flag(state,`${n} ${label.toLowerCase()}`));
    }
    map.replaceChildren();
    if(!w.projects.length){
      const empty=el('div','gp-empty-map');
      empty.append(el('h3','','Start with one project'),el('p','','Add your next project, or explore how a sample map works.'),button('Create a project','new-project',{cls:'gp-primary'}),' ',button('Try sample','demo'));
      map.append(empty);
    }
    w.projects.forEach((p,i)=>{
      const node=button('','pick',{id:p.id,cls:'gp-node'}), state=gpState(w,p);
      node.setAttribute('aria-pressed',String(p.id===selected));
      const island=gpIsland(p.id), shape=doc.createElementNS(svgNs,'svg');
      node.style.setProperty('--island-hue',island.hue);
      shape.classList.add('gp-island');shape.setAttribute('viewBox','0 0 100 100');shape.setAttribute('preserveAspectRatio','none');shape.setAttribute('aria-hidden','true');shape.setAttribute('focusable','false');
      for(const layer of ['coast','land','contour']){const poly=doc.createElementNS(svgNs,'polygon');poly.setAttribute('points',island.points);poly.setAttribute('class',layer);shape.append(poly);}
      const content=el('span','gp-node-content');
      content.append(el('span','gp-node-index',`✦   ${String(i+1).padStart(2,'0')}`),el('span','gp-node-name',p.name),flag(state),el('span','gp-node-foot',`${p.tasks.filter(t=>t.done).length}/${p.tasks.length} tasks`));
      const rail=el('span','gp-progress');rail.setAttribute('aria-hidden','true');
      const fill=el('span');fill.style.width=`${p.tasks.length?100*p.tasks.filter(t=>t.done).length/p.tasks.length:0}%`;rail.append(fill);content.append(rail);
      node.append(shape,content);map.append(node);
    });
    const n=w.projects.filter(p=>gpBlocked(w,p)).length;
    q('#gp-local').textContent=n?`${n} BLOCKED ROUTE${n===1?'':'S'}`:'LOCAL WORKSPACE';
    drawRoutes();
    renderDetail();
  }
  function section(title,label,action){const s=el('section','gp-part'), h=el('div','gp-part-head');h.append(el('h3','',title));if(action)h.append(button(label,action,{cls:'gp-text-btn'}));s.append(h);return s;}
  function row(title,subtitle,...controls){const wrap=el('div','gp-row'), text=el('div');text.append(el('strong','',title));if(subtitle)text.append(el('span','gp-meta',subtitle));wrap.append(text,...controls);return wrap;}
  function taskRow(t){return row(t.title,t.done?'Done':null,button(t.done?'↶':'✓','toggle-task',{id:t.id,cls:'gp-mini',label:(t.done?'Reopen ':'Complete ')+t.title}),button('⋯','edit-task',{id:t.id,cls:'gp-mini',label:'Edit '+t.title}));}
  function renderDetail(){
    const p=find();detail.replaceChildren();
    if(!p){detail.append(el('p','gp-kicker','PROJECT DETAIL'),el('h2','','Nothing selected'),el('p','gp-lead','Pick a project to see the next move, tools, and assistant access.'));return;}
    detail.append(el('p','gp-kicker','PROJECT DETAIL'));
    const title=el('div','gp-title-row'), controls=el('div','gp-actions');
    controls.append(button('Find','project-drawer',{label:'Find in '+p.name}),button('Edit','edit-project'));
    title.append(el('h2','',p.name),controls);detail.append(title);
    if(p.note)detail.append(el('p','gp-lead',p.note));
    const next=el('div','gp-next');next.append(flag(gpState(w,p)));
    const dependency=find(p.dependency), todo=p.tasks.find(t=>!t.done);
    if(dependency)next.append(el('p','gp-meta',`${gpBlocked(w,p)?'Waiting for':'Route from'} ${dependency.name}`));
    if(todo&&p.state!=='done')next.append(el('p','',`Next: ${todo.title}`));
    detail.append(next);
    const tasks=section('Tasks','＋ Add','new-task');
    if(!p.tasks.length)tasks.append(el('p','gp-muted','What’s the next move?'));
    [...p.tasks.filter(t=>!t.done),...p.tasks.filter(t=>t.done)].forEach(t=>tasks.append(taskRow(t)));detail.append(tasks);
    const tools=section('Linked tools','＋ Link','new-link');
    if(!p.links.length)tools.append(el('p','gp-muted','Add a clean HTTPS link you can open from this project.'));
    p.links.forEach(l=>tools.append(row(l.name,`${new URL(l.url).hostname} · ${l.share&&p.access!=='none'?'In assistant snapshot':'Human only'}`,
      button('Open ↗','open-link',{id:l.id,label:'Open '+l.name}),button('⋯','edit-link',{id:l.id,cls:'gp-mini',label:'Edit '+l.name}))));detail.append(tools);
    const a=section('Assistant handoff','Open','handoff');a.append(el('p','gp-muted',`${GP_ACCESS[p.access]} · Manual transfer only. No connected accounts.`));detail.append(a);
  }
  function openDialog(type,kicker,title){
    if(type!=='drawer'){for(const node of map.querySelectorAll('.is-dimmed'))node.classList.remove('is-dimmed');}
    mode=type;q('#gp-dialog-label').textContent=kicker;q('#gp-dialog-title').textContent=title;dialogContent.replaceChildren();proposal=null;
    if(!dialog.open){const returnTo=doc.activeElement;focusBack=r.contains(returnTo)?returnTo:null;dialog.showModal();}
  }
  function closeDialog(){for(const node of map.querySelectorAll('.is-dimmed'))node.classList.remove('is-dimmed');if(dialog.open)dialog.close();}
  dialog.addEventListener('close',()=>{
    if(dialog.open)return;
    mode='';proposal=null;
    const island=pendingFocus&&Array.from(map.querySelectorAll('.gp-node')).find(n=>n.dataset.id===pendingFocus);
    if(island){island.focus({preventScroll:true});island.scrollIntoView({block:'nearest'});}
    else if(focusBack?.isConnected)focusBack.focus();else q('[data-action=drawer]').focus();
    focusBack=null;pendingFocus='';
  });
  dialog.addEventListener('cancel',e=>{e.preventDefault();closeDialog();});
  function field(wrap,title,type,name,value,options={}){
    const l=el('label','',title), input=el(type==='select'?'select':type==='textarea'?'textarea':'input');
    if(type!=='select'&&type!=='textarea')input.type=type;
    input.name=name;
    if(type==='select')for(const [v,label] of options.items||[]){const opt=el('option','',label);opt.value=v;input.append(opt);}
    if(type==='checkbox')input.checked=!!value;else input.value=value??'';
    if(options.max)input.maxLength=options.max;
    if(options.placeholder)input.placeholder=options.placeholder;
    if(options.help){const s=el('span','gp-field-help',options.help);l.append(s);}
    l.append(input);wrap.append(l);return input;
  }
  function prepareForm(){const f=el('div','gp-fields');dialogContent.append(f);return f;}
  function addError(f){const n=el('p','gp-error');n.id='gp-error';n.setAttribute('role','alert');f.append(n);}
  function formButtons(f,action,remove,id){const a=el('div','gp-actions');a.append(button('Save',action,{cls:'gp-primary',id}),button('Cancel','close'));if(remove)a.append(button('Delete',remove,{cls:'gp-danger',id}));f.append(a);addError(f);}
  function projectForm(p){
    openDialog('project','MAP',p?'Edit project':'New project');const f=prepareForm();
    const first=field(f,'Project name','text','name',p?.name,{max:70});
    field(f,'Status','select','state',p?.state||'moving',{items:Object.entries(GP_LABEL)});
    field(f,'Current focus','textarea','note',p?.note,{max:240,help:'Short project context; never enter passwords, tokens or other secrets.'});
    field(f,'Wait for another project','select','dependency',p?.dependency||'',{items:[['','No dependency'],...w.projects.filter(x=>x.id!==p?.id&&!gpCycle(w,p?.id||'',x.id)).map(x=>[x.id,x.name])]});
    field(f,'Assistant handoff','select','access',p?.access||'none',{items:Object.entries(GP_ACCESS),help:'Controls what this board can share manually. Does not grant access to accounts.'});
    formButtons(f,'save-project',p?'delete-project':null,p?.id);first.focus();
  }
  function taskForm(t){
    openDialog('task',find().name,t?'Edit task':'New task');const f=prepareForm();
    const first=field(f,'Task','text','title',t?.title,{max:140,help:'Do not include secrets in task text.'});
    formButtons(f,'save-task',t?'delete-task':null,t?.id);first.focus();
  }
  function linkForm(l){
    openDialog('link',find().name,l?'Edit tool link':'Link a tool');const f=prepareForm();
    const first=field(f,'Link label','text','name',l?.name,{max:60});
    field(f,'Tool URL','url','url',l?.url,{max:2048,placeholder:'https://example.com/project',help:'Use a clean HTTPS destination. No login links, account keys, URL parameters or fragments.'});
    field(f,'Include in assistant snapshot','checkbox','share',l?.share,{help:'Off by default. This shares only the destination, never account access.'});
    formButtons(f,'save-link',l?'delete-link':null,l?.id);first.focus();
  }
  function deletion(action,id,name){
    openDialog('delete','CONFIRM','Delete '+name+'?');const f=prepareForm();f.append(el('p','gp-muted','This removes it from Game Plan. It does not change any linked service.'));
    const a=el('div','gp-actions');a.append(button('Cancel','close'),button('Delete',action,{id,cls:'gp-danger'}));f.append(a);addError(f);a.firstElementChild.focus();
  }
  function drawer(initialScope=''){
    openDialog('drawer','QUICK DRAWER','Find your next move');const f=prepareForm();
    scope=initialScope;
    const box=field(f,'Find projects, tasks or tools','search','query','',{placeholder:'Type to filter…',help:'Enter jumps to the first match. Escape returns you to the map.'});
    const s=field(f,'Look in','select','scope',initialScope,{items:[['','All projects'],...w.projects.map(p=>[p.id,p.name])]});
    const a=el('div','gp-actions');a.append(button('＋ Project','new-project'));if(find())a.append(button('＋ Task','drawer-add'));f.append(a);
    const inline=el('div','gp-inline');inline.hidden=true;
    const newTask=field(inline,'','text','inline-task','',{max:140,placeholder:'New task. Leave out secrets.'});
    const add=button('Add','inline-save',{cls:'gp-primary'});
    const results=el('div','gp-results');a.after(inline);
    inline.append(add);f.append(results);addError(f);
    function setInlineTarget(){const p=find(s.value)||find();add.dataset.id=p?.id||'';newTask.setAttribute('aria-label',`New task in ${p?.name||'selected project'}`);newTask.placeholder=`New task in ${p?.name||'selected project'}`;}
    newTask.addEventListener('keydown',e=>{if(e.key==='Enter'){e.preventDefault();e.stopPropagation();add.click();}if(e.key==='Escape'){e.preventDefault();e.stopPropagation();inline.hidden=true;q('[data-action=drawer-add]').focus();}});
    inline.setTarget=setInlineTarget;
    function list(){
      const search=box.value.trim().toLocaleLowerCase();scope=s.value;setInlineTarget();
      const rank={review:0,blocked:1,moving:2,done:3};
      const projects=w.projects.filter(p=>!scope||p.id===scope).sort((p,b)=>rank[gpState(w,p)]-rank[gpState(w,b)]);
      results.replaceChildren();
      const hits=new Set();
      for(const p of projects){
        const {project,tasks}=gpSearch(p,search);
        if(!project&&!tasks.length)continue;
        hits.add(p.id);
        const group=el('div','gp-result-group');group.append(row(p.name,GP_LABEL[gpState(w,p)],button('Locate ↗','drawer-pick',{id:p.id,label:'Locate '+p.name})));
        if(search){
          const tools=p.links.filter(l=>l.name.toLocaleLowerCase().includes(search));
          tools.forEach(l=>group.append(row(l.name,'Linked tool')));
          if(p.note.toLocaleLowerCase().includes(search))group.append(el('p','gp-meta',p.note));
        }
        tasks.forEach(t=>group.append(row(t.title,t.done?'Done':'Task',button(t.done?'Reopen':'Done','drawer-toggle',{id:t.id,label:(t.done?'Reopen ':'Complete ')+t.title}))));results.append(group);
      }
      for(const node of map.querySelectorAll('.gp-node'))node.classList.toggle('is-dimmed',Boolean(search)&&!hits.has(node.dataset.id));
      if(!results.firstChild)results.append(el('p','gp-muted','No matching projects, tasks or tools.'));
    }
    s.addEventListener('change',list);box.addEventListener('input',list);box.addEventListener('keydown',e=>{if(e.key==='Enter'){e.preventDefault();results.querySelector('[data-action=drawer-pick]')?.click();}});
    results.refresh=list;list();box.focus();
  }
  function handoff(){
    const p=find();openDialog('handoff',p.name,'Assistant handoff');const f=prepareForm();
    f.append(el('p','gp-muted','Manual transfer only. Game Plan does not connect an assistant to this board, your browser session or your accounts.'));
    if(p.access==='none'){f.append(el('p','','No access. Change assistant handoff in Edit project to share a snapshot.'));return;}
    const out=field(f,'Snapshot to share','textarea','snapshot',JSON.stringify(gpSnapshot(w,p),null,2),{help:'Review before sharing. Only explicitly shared tool links are included.'});out.readOnly=true;
    f.append(button('Select snapshot','select-snapshot'));
    if(p.access==='draft'){
      const help=el('details');help.append(el('summary','','Proposal format'),el('pre','gp-preview',JSON.stringify({format:'game-plan-proposal',version:1,projectId:p.id,revision:w.revision,operation:'add-task',title:'Proposed task'},null,2)),el('p','gp-muted','For a completion use operation “complete-task” and taskId from the snapshot instead of title.'));
      f.append(help);
      field(f,'Paste a proposal','textarea','proposal','',{max:4096,help:'The board does not act on pasted text until you review and apply it.'});
      f.append(button('Review proposal','preview-proposal'));
      const preview=el('p','gp-preview');preview.id='gp-preview';f.append(preview);
      const apply=button('Apply proposal','apply-proposal',{cls:'gp-primary'});apply.hidden=true;f.append(apply);
      q('[name=proposal]').addEventListener('input',()=>{proposal=null;preview.textContent='';apply.hidden=true;error('');});
    }
    addError(f);
  }
  async function launch(p,l){
    const url=gpUrl(l.url);
    if(!url)return announce('This tool link is not a clean HTTPS destination.',true);
    try{
      const res=await ctx.post('sysCall',{op:'browserOpen',url});
      // Sandbox receives the host's data; shadow mode receives the full response.
      if(!res||res.success===false)throw Error(res?.error||'The shell did not open this link.');
      announce(`Opened ${l.name} in the shell browser.`);
    }catch(e){announce(e.message||'The shell did not open this link.',true);}
  }
  const val=name=>q(`[name=${name}]`)?.value||'';
  const doSave=async(fn,msg)=>{const ok=await commit(fn,msg);if(ok)closeDialog();return ok;};
  async function act(b){
    const id=b.dataset.id, p=find();
    switch(b.dataset.action){
      case 'close':closeDialog();break;
      case 'drawer':drawer();break;
      case 'project-drawer':if(p)drawer(p.id);break;
      case 'demo':if(!w.projects.length)await commit(n=>{n.projects=gpDemo();},'Four sample projects added.');break;
      case 'pick':if(find(id)){selected=id;render();Array.from(map.querySelectorAll('.gp-node')).find(n=>n.dataset.id===id)?.focus();}break;
      case 'drawer-pick':if(find(id)){selected=id;pendingFocus=id;closeDialog();render();}break;
      case 'drawer-add':{const form=q('.gp-inline');form.setTarget();form.hidden=false;q('[name=inline-task]').focus();break;}
      case 'inline-save':{
        const target=find(id), input=q('[name=inline-task]'), title=gpText(input?.value,140);
        if(!target||!title)return error('Enter a task title.');
        const ok=await commit(n=>{const x=n.projects.find(i=>i.id===target.id);if(!x||x.tasks.length>=GP_MAX)throw Error('This project cannot accept another task.');x.tasks.push({id:gpId(),title,done:false});},'Task added to '+target.name+'.');
        if(ok&&mode==='drawer'){input.value='';q('.gp-inline').hidden=true;q('[name=query]').value=title;q('.gp-results').refresh();q('[name=query]').focus();error('');}
        break;}
      case 'new-project':projectForm();break;
      case 'edit-project':if(p)projectForm(p);break;
      case 'new-task':if(p)taskForm();break;
      case 'edit-task':if(p?.tasks.some(t=>t.id===id))taskForm(p.tasks.find(t=>t.id===id));break;
      case 'new-link':if(p)linkForm();break;
      case 'edit-link':if(p?.links.some(l=>l.id===id))linkForm(p.links.find(l=>l.id===id));break;
      case 'open-link':{const l=p?.links.find(i=>i.id===id);if(l)await launch(p,l);break;}
      case 'handoff':if(p)handoff();break;
      case 'select-snapshot':{const a=q('[name=snapshot]');a.focus();a.select();break;}
      case 'preview-proposal':{
        error('');const preview=q('#gp-preview'),apply=q('[data-action=apply-proposal]');preview.textContent='';apply.hidden=true;proposal=null;
        try{proposal=gpProposal(val('proposal'),w,p);preview.textContent=proposal.operation==='add-task'?`Add task: ${proposal.title}`:`Complete task: ${p.tasks.find(t=>t.id===proposal.taskId).title}`;apply.hidden=false;}
        catch(e){error(e.message);}break;}
      case 'apply-proposal':{
        if(!proposal)break;
        await doSave(n=>{
          const x=n.projects.find(i=>i.id===p.id), change=gpProposal(JSON.stringify(proposal),n,x);
          if(change.operation==='add-task'){
            if(x.tasks.length>=GP_MAX)throw Error('This project is full.');
            x.tasks.push({id:gpId(),title:change.title,done:false});
          }else x.tasks.find(t=>t.id===change.taskId).done=true;
        },'Proposal applied to this workspace.');break;}
      case 'save-project':{
        const name=gpText(val('name'),70),note=gpText(val('note'),240),state=val('state'),access=val('access'),dependency=val('dependency');
        if(!name)return error('Enter a project name.');
        if(!Object.hasOwn(GP_LABEL,state)||!Object.hasOwn(GP_ACCESS,access))return error('Select a valid status and handoff setting.');
        const key=id||gpId();
        await doSave(n=>{
          if(dependency&&(gpCycle(n,key,dependency)||!n.projects.some(x=>x.id===dependency)))throw Error('Choose a valid dependency without a loop.');
          const x=n.projects.find(i=>i.id===key);
          if(x){Object.assign(x,{name,note,state,access,dependency});}
          else {if(n.projects.length>=GP_MAX)throw Error('This workspace is full.');n.projects.push({id:key,name,note,state,access,dependency,tasks:[],links:[]});}
        },'Project saved.');
        if(find(key)&&!dialog.open){selected=key;render();}break;}
      case 'save-task':{
        if(!p)break;const title=gpText(val('title'),140);
        if(!title)return error('Enter a task title.');
        await doSave(n=>{const x=n.projects.find(i=>i.id===p.id), t=x.tasks.find(t=>t.id===id);if(t)t.title=title;else{if(x.tasks.length>=GP_MAX)throw Error('This project is full.');x.tasks.push({id:gpId(),title,done:false});}},'Task saved.');break;}
      case 'save-link':{
        if(!p)break;const name=gpText(val('name'),60),url=gpUrl(val('url')),share=q('[name=share]').checked;
        if(!name||!url)return error('Enter a label and a clean HTTPS link without credentials, parameters or a fragment.');
        await doSave(n=>{const x=n.projects.find(i=>i.id===p.id), l=x.links.find(l=>l.id===id);if(l)Object.assign(l,{name,url,share});else{if(x.links.length>=12)throw Error('This project already has 12 tools.');x.links.push({id:gpId(),name,url,share});}},'Tool link saved.');break;}
      case 'toggle-task':case 'drawer-toggle':{
        const target=b.dataset.action==='toggle-task'?p:w.projects.find(x=>x.tasks.some(t=>t.id===id));if(!target)break;
        const ok=await commit(n=>{const t=n.projects.find(i=>i.id===target.id)?.tasks.find(t=>t.id===id);if(!t)throw Error('Task no longer exists.');t.done=!t.done;},'Task updated.');
        if(ok&&mode==='drawer'){q('.gp-results')?.refresh();Array.from(q('.gp-results')?.querySelectorAll('button')||[]).find(btn=>btn.dataset.id===id)?.focus();}break;}
      case 'delete-project':if(p?.id===id)deletion('confirm-project',id,p.name);break;
      case 'delete-task':{const t=p?.tasks.find(i=>i.id===id);if(t)deletion('confirm-task',id,t.title);break;}
      case 'delete-link':{const l=p?.links.find(i=>i.id===id);if(l)deletion('confirm-link',id,l.name);break;}
      case 'confirm-project':await doSave(n=>{n.projects=n.projects.filter(i=>i.id!==id);n.projects.forEach(i=>{if(i.dependency===id)i.dependency='';});},'Project deleted.');break;
      case 'confirm-task':await doSave(n=>{const x=n.projects.find(i=>i.id===p.id);x.tasks=x.tasks.filter(i=>i.id!==id);},'Task deleted.');break;
      case 'confirm-link':await doSave(n=>{const x=n.projects.find(i=>i.id===p.id);x.links=x.links.filter(i=>i.id!==id);},'Link deleted.');break;
    }
  }
  r.addEventListener('click',e=>{const b=e.target.closest('button[data-action]');if(b&&loaded&&!saving)act(b).catch(e=>error(e.message||'Game Plan could not finish that action.'));});
  r.addEventListener('keydown',e=>{
    if(!loaded||saving)return;
    if(e.key==='/'&&!e.metaKey&&!e.ctrlKey&&!e.altKey&&!dialog.open&&!e.target.closest('input,textarea,select,[contenteditable]')){e.preventDefault();drawer();}
    if(e.key==='Enter'&&dialog.open&&e.target.matches('input[type=text],input[type=url]')){
      const b=q('dialog .gp-primary');if(b){e.preventDefault();b.click();}
    }
  });
  doc.addEventListener('keydown',e=>{
    if(ctx.container===r && e.target===doc.body && e.key==='/' && loaded&&!saving&&!dialog.open){e.preventDefault();drawer();}
  });
  (async()=>{
    try{w=gpDecode(await ctx.storage.get(GP_KEY));loaded=true;render();}
    catch(_){map.replaceChildren(el('p','gp-empty-map','Game Plan couldn’t read its workspace. No saved data was changed.'));announce('Close and reopen Game Plan to try again.',true);}
    finally{saveBusy(false);}
  })();
}
