// SPDX-License-Identifier: AGPL-3.0-or-later
// Browser preview only. The native .asaapp does not load this adapter.
const previewRoot=document.getElementById('app-root');
const previewLabel=document.createElement('p');
previewLabel.className='gp-preview-label';
previewLabel.textContent='BROWSER PREVIEW · TEST DATA ONLY · NO SYSTEM OR ASSISTANT CONNECTION';
previewRoot.querySelector('.gp-wrap').prepend(previewLabel);
const previewKey='game-plan.browser-preview.';
mount({container:document,storage:{
  async get(k){return localStorage.getItem(previewKey+k);},
  async set(k,v){localStorage.setItem(previewKey+k,v);return true;}
},async post(type){
  return {success:false,error:type==='sysCall'?'Tool launch is available only in the system app.':'Not available in browser preview.'};
}});
