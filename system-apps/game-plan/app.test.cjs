// SPDX-License-Identifier: AGPL-3.0-or-later
const test=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const vm=require('node:vm');
const api=vm.runInNewContext(fs.readFileSync(__dirname+'/app.js','utf8')+'\n({gpUrl,gpDecode,gpSnapshot,gpProposal,gpState,gpCycle,gpDemo,gpIsland,gpSearch})',{URL});
const fresh=()=>({version:1,revision:7,projects:api.gpDemo()});
const apply=(p,w,op)=>api.gpProposal(JSON.stringify({format:'game-plan-proposal',version:1,projectId:p.id,revision:w.revision,...op}),w,p);

test('native package matches sources and asks for existing browser access only',()=>{
  const pk=JSON.parse(fs.readFileSync(__dirname+'/game-plan.asaapp'));
  assert.equal(pk.system,true);
  assert.equal(pk.privilege,1);
  assert.deepEqual(pk.permissions,['sysCall:browserOpen']);
  assert.equal(pk.name,pk.manifest.appId);
  assert.equal(pk.manifest.dataSource.type,'NONE');
  for(const ext of ['html','css','js'])assert.equal(pk.manifest.ui[ext],fs.readFileSync(__dirname+'/app.'+ext,'utf8'));
});
test('only clean HTTPS destinations are stored or passed to browserOpen',()=>{
  assert.equal(api.gpUrl('https://example.com/board'),'https://example.com/board');
  for(const bad of ['javascript:alert(1)','file:///etc/passwd','http://example.com','https://user:pw@example.com/a','https://example.com?x=1','https://example.com/#invite','https://example.com/%3Ftoken','https://example.com/%2574oken','https://example.com/token/opaque','https://example.com/glpat-example','https://example.com/a b'])assert.equal(api.gpUrl(bad),null,bad);
});
test('handoff is opt-in, excludes human-only links, and cannot access accounts',()=>{
  const w=fresh(), p=w.projects[0];
  p.links.push({id:'shared',name:'Shared homepage',url:'https://example.org/',share:true});
  const b=JSON.parse(JSON.stringify(api.gpSnapshot(w,p)));
  assert.equal(b.projectId,p.id);
  assert.deepEqual(b.allowedProposals,['add-task','complete-task']);
  assert.deepEqual(b.project.links,[{name:'Shared homepage',url:'https://example.org/'}]);
  p.access='read';
  assert.equal(api.gpSnapshot(w,p).allowedProposals.length,0);
  assert.throws(()=>apply(p,w,{operation:'add-task',title:'Draft'}),/does not allow/);
  p.access='none';
  assert.throws(()=>api.gpSnapshot(w,p),/no assistant access/);
});
test('proposal validation only permits task additions and unfinished completions at exact revision',()=>{
  const w=fresh(),p=w.projects[0];
  assert.equal(apply(p,w,{operation:'add-task',title:' Draft the caption '}).title,'Draft the caption');
  assert.equal(apply(p,w,{operation:'complete-task',taskId:'sample-outline'}).taskId,'sample-outline');
  assert.throws(()=>apply(p,w,{operation:'complete-task',taskId:'sample-notes'}),/already done/);
  assert.throws(()=>apply(p,w,{operation:'complete-task',taskId:'sample-trail'}),/missing/);
  assert.throws(()=>apply(p,w,{operation:'add-task',title:'Draft',revision:6}),/out of date/);
  assert.throws(()=>apply(p,w,{operation:'add-task',title:'Draft',projectId:'sample-launch'}),/not a proposal for this project/);
  assert.throws(()=>apply(p,w,{operation:'add-task',title:'Draft',link:'https://example.com'}),/Unsupported proposal fields/);
  assert.throws(()=>apply(p,w,{operation:'open-tool',title:'Draft'}),/Only adding or completing/);
  assert.throws(()=>apply(p,w,{operation:'add-task',title:' '}),/task title/);
});
test('routes unblock after marking upstream done; rejects circular dependency',()=>{
  const w=fresh(),[a,b]=w.projects;
  assert.equal(api.gpState(w,b),'blocked');
  assert.equal(api.gpCycle(w,a.id,b.id),true);
  a.state='done';
  assert.equal(api.gpState(w,b),'moving');
});
test('decoder fails closed on malformed records, drops hidden data fields and invalid links',()=>{
  const w=fresh();
  w.projects[0].credential='not-a-real-secret';
  w.projects[0].links.push({id:'invalid',url:'file:///test',name:'Not a URL'});
  const out=api.gpDecode(JSON.stringify(w));
  assert.equal(out.projects[0].credential,undefined);
  assert.equal(out.projects[0].links.length,1);
  w.projects[1].id=w.projects[0].id;
  assert.throws(()=>api.gpDecode(JSON.stringify(w)),/Invalid workspace records/);
});


test('island coast is stable and does not encode project text',()=>{
  assert.equal(api.gpIsland('sample-atlas').points,api.gpIsland('sample-atlas').points);
  assert.notEqual(api.gpIsland('sample-atlas').points,api.gpIsland('sample-launch').points);
  assert.match(api.gpIsland('sample-atlas').points,/^[0-9., -]+$/);
});
test('find matches project context and link labels without searching URL contents',()=>{
  const p=fresh().projects[0];
  assert.equal(api.gpSearch(p,'prepare a first').project,true);
  assert.equal(api.gpSearch(p,'example project home').project,true);
  assert.equal(api.gpSearch(p,'example.com').project,false);
  assert.equal(api.gpSearch(p,'guide outline').tasks[0].id,'sample-outline');
  assert.equal(api.gpSearch(p,'').tasks.length,1);
});
