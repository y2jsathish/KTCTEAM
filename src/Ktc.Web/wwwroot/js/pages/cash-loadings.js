// Physical loadings under /data/cash/loadings: pending until a person confirms them.
(function(){const K=KTC,$=id=>document.getElementById(id);
 const n=v=>Number(v).toLocaleString();
 let rows=[],editing=null;
 const fail=e=>K.toast(e.message||String(e),'error');
 const localInput=d=>new Date(d-d.getTimezoneOffset()*60000).toISOString().slice(0,16);
 const input=()=>({atmId:$('lAtm').value,loadedUtc:new Date($('lAt').value).toISOString(),outcome:$('lOutcome').value,notes100:+$('l100').value||0,notes500:+$('l500').value||0,notes1000:+$('l1000').value||0,remarks:$('lRemarks').value});
 function reset(){editing=null;$('formTitle').textContent='Record a loading';$('lSave').textContent='Save as pending';$('lCancel').classList.add('d-none');$('lAtm').disabled=false;$('lAt').value=localInput(new Date());$('lOutcome').value='Full';['l100','l500','l1000'].forEach(i=>$(i).value=0);$('lRemarks').value='';}
 async function list(){
  rows=await K.api('/data/cash/loadings?status='+$('lStatus').value);
  $('loads').querySelector('tbody').innerHTML=rows.map(r=>`<tr><td><a href="/Cash/Atm/${encodeURIComponent(r.atmId)}">${K.esc(r.atmName)}</a></td><td class="text-nowrap">${K.local(r.loadedUtc)}</td><td>${K.esc(r.outcome)}</td><td class="text-end num">${n(r.notes100)}</td><td class="text-end num">${n(r.notes500)}</td><td class="text-end num">${n(r.notes1000)}</td><td class="text-end num">${n(r.amount)}</td><td class="small" title="${K.esc(r.remarks)}">${K.esc(r.source)}${r.orderId?' #'+r.orderId:''}</td><td class="small">${K.esc(r.createdBy)}</td>
   <td><span class="sbadge ${r.status==='Confirmed'?'ok':r.status==='Rejected'?'crit':'warn'}">${K.esc(r.status)}</span>${r.decidedBy?`<div class="small text-muted">${K.esc(r.decidedBy)}</div>`:''}</td>
   <td class="text-nowrap">${r.status==='Pending'?`<button type="button" class="btn btn-sm btn-outline-success" data-ok="${r.id}">Confirm</button> <button type="button" class="btn btn-sm btn-outline-secondary" data-edit="${r.id}">Correct</button> <button type="button" class="btn btn-sm btn-outline-danger" data-no="${r.id}">Reject</button>`:''}</td></tr>`).join('')||'<tr><td colspan="11" class="text-muted">Nothing here.</td></tr>';
 }
 const act=async f=>{try{const r=await f();if(r&&r.message)K.toast(r.message);await list();}catch(e){fail(e);}};
 document.addEventListener('click',e=>{const b=e.target.closest('button');if(!b)return;const d=b.dataset;
  if(d.ok)act(()=>K.api(`/data/cash/loadings/${d.ok}/confirm`,{json:{}}));
  if(d.no&&confirm('Reject this loading record?'))act(()=>K.api(`/data/cash/loadings/${d.no}/reject`,{method:'POST'}));
  if(d.all&&confirm(`Confirm every pending ${d.all} loading?`))act(()=>K.api('/data/cash/loadings/confirm-all?source='+d.all,{method:'POST'}));
  if(d.edit){const r=rows.find(x=>x.id==d.edit);editing=r.id;$('formTitle').textContent='Correct and confirm: '+r.atmName;$('lSave').textContent='Save correction';$('lCancel').classList.remove('d-none');
   $('lAtm').value=r.atmId;$('lAtm').disabled=true;$('lAt').value=localInput(new Date(r.loadedUtc));$('lOutcome').value=r.outcome;$('l100').value=r.notes100;$('l500').value=r.notes500;$('l1000').value=r.notes1000;$('lRemarks').value=r.remarks;$('formTitle').scrollIntoView();}
 });
 $('lSave').onclick=()=>{if(!$('lAt').value){K.toast('Enter when the ATM was loaded.','warn');return;}
  act(async()=>{const r=await K.api(editing?`/data/cash/loadings/${editing}/confirm`:'/data/cash/loadings',{json:editing?{corrected:input()}:input()});K.toast(r.status==='Confirmed'?'Confirmed':'Saved as pending: someone else has to confirm it','ok');reset();});};
 $('lCancel').onclick=reset;
 $('lStatus').onchange=()=>list().catch(fail);
 $('fromKtc').onclick=()=>act(()=>K.api('/data/cash/loadings/from-ktc',{method:'POST'}));
 K.api('/data/cash/forecast').then(f=>{$('lAtm').innerHTML=f.atms.slice().sort((a,b)=>a.atmName.localeCompare(b.atmName)).map(a=>`<option value="${K.esc(a.atmId)}">${K.esc(a.atmName)}</option>`).join('');}).catch(fail);
 reset();list().catch(fail);
})();
