// Replenishment plan: GET /data/cash/plan, orders/overrides under /data/cash/*. Recommendations only; orders need approval.
(function(){const K=KTC,$=s=>document.getElementById(s),P=window.CASHPLAN||{};
 const n=v=>v==null?'–':Number(v).toLocaleString(), pc=v=>v==null?'–':Number(v).toFixed(0);
 const PC={P1:'crit',P2:'warn',P3:'ok',P4:'unknown'};
 const badge=(t,c)=>`<span class="sbadge ${c||'unknown'} text-nowrap">${K.esc(t)}</span>`;
 const SC={Draft:'warn',Approved:'ok',Dispatched:'ok',Acknowledged:'ok',Completed:'ok',Rejected:'crit',Cancelled:'unknown'};
 const kpi=(l,v,c)=>`<div class="kpi ${c||''}"><div class="l">${l}</div><div class="v">${v}</div><div class="d">&nbsp;</div></div>`;
 const loads=a=>a.filter(x=>x.loadNotes>0).map(x=>`AED${x.denomination}: ${n(x.loadNotes)}`).join('<br>')||'–';
 const post=(u,b,m)=>K.api(u,{method:m||'POST',headers:{'Content-Type':'application/json'},body:b==null?undefined:JSON.stringify(b)});
 const act=async(f,ok)=>{try{await f();if(ok)K.toast(ok);await orders();}catch(e){K.toast(e.message||String(e),'danger');}};

 async function plan(){
  const d=await K.api('/data/cash/plan');
  $('gen').textContent='Computed '+K.local(d.generatedUtc);
  $('warnings').innerHTML=(d.warnings||[]).map(w=>`<div class="alert alert-warning py-1 small mb-1">${K.esc(w)}</div>`).join('');
  const c=p=>d.visits.filter(v=>v.priority===p).length;
  $('kpis').innerHTML=kpi('ATMs considered',n(d.atmsConsidered))+kpi('Visits recommended',d.visits.length)+kpi('P1 (12h)',c('P1'),c('P1')?'crit':'')+kpi('P2 (24h)',c('P2'),c('P2')?'warn':'')+kpi('Total load (AED)',n(d.visits.reduce((t,v)=>t+v.totalAmount,0)))+kpi('No history',n(d.atmsWithoutHistory));
  $('visits').querySelector('tbody').innerHTML=d.visits.map(v=>`<tr><td>${badge(v.priority,PC[v.priority])}</td><td><a href="/Cash/Atm/${encodeURIComponent(v.atmId)}">${K.esc(v.atmName)}</a></td><td>${K.esc(v.region)}</td><td>${K.esc(v.city||'')}</td><td class="small">${K.esc(v.location||'')}${v.branch?`<br><span class="text-muted">${K.esc(v.branch)}</span>`:''}</td><td class="text-end">${pc(v.currentPct)}</td><td class="text-end">${pc(v.forecastPct)}</td><td>${v.expectedCashoutUtc?K.local(v.expectedCashoutUtc):'–'}</td><td class="small">${K.local(v.visitFromUtc)}<br>to ${K.local(v.visitToUtc)}</td><td class="small">${loads(v.loads)}</td><td class="text-end">${n(v.totalAmount)}</td><td>${Math.round(v.confidence||0)}%</td><td class="small">${(v.sameSiteAddOn?'Same-site add-on. ':'')+(v.manual?'Manual override. ':'')+K.esc((v.comments||[]).join(' '))}</td></tr>`).join('')||'<tr><td colspan="13" class="text-muted">No ATM needs a visit now.</td></tr>';
  const vb=Object.fromEntries(d.visits.map(v=>[v.atmId,v]));
  $('trips').innerHTML=d.trips.length?`<table class="table table-sm"><thead><tr><th>Trip</th><th>Region</th><th>Date</th><th>ATMs and locations</th><th class="text-end">Stops</th><th class="text-end">AED</th></tr></thead><tbody>${d.trips.map((t,i)=>`<tr><td>${i+1}</td><td>${K.esc(t.region)}</td><td>${K.esc(t.date)}</td><td class="small">${t.atmIds.map(id=>{const v=vb[id]||{};return K.esc(v.atmName||id)+(v.location||v.city?` <span class="text-muted">(${K.esc([v.location,v.city].filter(Boolean).join(', '))})</span>`:'');}).join('<br>')}</td><td class="text-end">${t.stops}</td><td class="text-end">${n(t.totalCash)}</td></tr>`).join('')}</tbody></table>`:'<span class="text-muted">No trips.</span>';
 }
 async function orders(){
  const s=$('oStatus').value,l=await K.api('/data/cash/orders?take=50'+(s?'&status='+s:''));
  $('orders').querySelector('tbody').innerHTML=l.map(o=>`<tr><td>${o.id}</td><td>${K.esc(String(o.orderDay).slice(0,10))}</td><td>${K.esc(o.slot)}</td><td>${badge(o.status,SC[o.status])}</td><td class="text-end">${o.lines}</td><td class="text-end">${n(o.totalAmount)}</td><td>${K.esc(o.createdBy)}</td><td>${K.esc(o.approvedBy||'')}</td><td>${K.esc(o.dispatchReference||'')}</td><td class="text-nowrap">
   <a class="btn btn-sm btn-outline-secondary" href="/data/cash/orders/${o.id}/export?format=xlsx" title="Excel"><i class="bi bi-file-earmark-excel"></i></a> <a class="btn btn-sm btn-outline-secondary" href="/data/cash/orders/${o.id}/export?format=pdf" title="PDF"><i class="bi bi-file-earmark-pdf"></i></a>
   ${P.op&&['Approved','Dispatched','Acknowledged','Completed'].includes(o.status)?`<a class="btn btn-sm btn-outline-primary" href="/data/cash/orders/${o.id}/export?format=brinks" title="Brinks replenishment request (Excel)">Brinks</a>`:''}
   ${P.op&&o.status==='Draft'?`<button class="btn btn-sm btn-outline-success" data-a="approve" data-id="${o.id}">Approve</button> <button class="btn btn-sm btn-outline-danger" data-a="Rejected" data-id="${o.id}">Reject</button>`:''}
   ${P.op&&o.status==='Approved'?`<button class="btn btn-sm btn-primary" data-a="dispatch" data-id="${o.id}">Dispatch</button>`:''}
   ${P.op&&(o.status==='Dispatched'||o.status==='Acknowledged')?`<button class="btn btn-sm btn-outline-success" data-a="Completed" data-id="${o.id}">Mark completed</button>`:''}
   ${P.op&&['Approved','Dispatched','Acknowledged','Completed'].includes(o.status)?`<button class="btn btn-sm btn-outline-primary" data-loads="${o.id}" title="Add pending loading records for this order">Record loadings</button>`:''}
   ${P.op&&['Draft','Approved','Dispatched','Acknowledged'].includes(o.status)?`<button class="btn btn-sm btn-outline-danger" data-a="Cancelled" data-id="${o.id}">Cancel</button>`:''}</td></tr>`).join('')||'<tr><td colspan="10" class="text-muted">No orders.</td></tr>';
 }
 async function overrides(){
  const l=await K.api('/data/cash/overrides');
  $('ovr').innerHTML=l.length?l.map(o=>`<div class="border-bottom py-1"><b>${K.esc(o.atmId)}</b> ${K.esc(o.type)} <code>${K.esc(o.payloadJson)}</code> until ${K.local(o.validUntilUtc)}<br><span class="text-muted">${K.esc(o.reason)} (${K.esc(o.createdBy)})</span>${P.op?` <button class="btn btn-sm btn-link text-danger p-0" data-rev="${o.id}">Revoke</button>`:''}</div>`).join(''):'<span class="text-muted">No active overrides.</span>';
 }
 document.addEventListener('click',e=>{
  const b=e.target.closest('button');if(!b)return;
  if(b.dataset.a){const id=b.dataset.id,a=b.dataset.a;
   if(a==='approve')act(()=>post(`/data/cash/orders/${id}/approve`),'Order approved');
   else if(a==='dispatch'){if(confirm('Send order '+id+' to the cash-in-transit company?'))act(()=>post(`/data/cash/orders/${id}/dispatch`),'Order dispatched');}
   else if(confirm(a+' order '+id+'?'))act(()=>post(`/data/cash/orders/${id}/status`,{status:a}),'Order '+a.toLowerCase());}
  if(b.dataset.loads)act(async()=>{const r=await post('/data/cash/loadings/from-order/'+b.dataset.loads);K.toast(r.message);location.href='/Cash/Loadings';},null);
  if(b.dataset.rev)act(async()=>{await post('/data/cash/overrides/'+b.dataset.rev,null,'DELETE');await overrides();plan();},'Override revoked');
 });
 $('oStatus').onchange=()=>orders().catch(e=>K.toast(e.message,'danger'));
 const g=$('genOrder');if(g)g.onclick=()=>act(async()=>{const r=await post('/data/cash/orders/generate',{slot:'Manual'});K.toast(r.message);},null);
 const a=$('oAdd');if(a)a.onclick=()=>act(async()=>{await post('/data/cash/overrides',{atmId:$('oAtm').value,type:$('oType').value,payloadJson:$('oPayload').value||'{}',reason:$('oReason').value,validHours:+$('oHours').value||24});$('oReason').value='';await overrides();plan();},'Override added');
 // order rule per client: edits the "clients" part of the same settings
 async function clientRules(){
  const [s,f]=await Promise.all([K.api('/data/cash/plan-settings'),K.api('/data/cash/forecast')]);
  $('setJson').value=JSON.stringify(s,null,2);
  const sel=$('crClient'),was=sel.value,names=[...new Set(f.atms.map(a=>a.client).filter(Boolean))].sort();
  sel.innerHTML=names.map(c=>`<option>${K.esc(c)}</option>`).join('');if(names.includes(was))sel.value=was;
  const show=()=>{const c=(s.clients||{})[sel.value]||{};$('crRule').value=c.orderRule||'';$('crBasis').value=c.fillBasis||'';$('crMsg').textContent='';};
  sel.onchange=show;show();
  $('crSave').onclick=async()=>{try{
   const c=Object.assign({},(s.clients||{})[sel.value]);
   for(const [k,v] of [['orderRule',$('crRule').value],['fillBasis',$('crBasis').value]]){if(v)c[k]=v;else delete c[k];}
   const clients=Object.assign({},s.clients);if(Object.keys(c).length)clients[sel.value]=c;else delete clients[sel.value];
   await post('/data/cash/plan-settings',{json:JSON.stringify(Object.assign({},s,{clients}))},'PUT');
   await clientRules();$('crMsg').textContent='Saved.';plan();}catch(e){$('crMsg').textContent=e.message||String(e);}};
 }
 if(P.admin){clientRules().catch(e=>$('crMsg').textContent=e.message||String(e));
  $('setSave').onclick=async()=>{try{await post('/data/cash/plan-settings',{json:$('setJson').value},'PUT');$('setMsg').textContent='Saved. Applies to the next plan.';await clientRules();plan();}catch(e){$('setMsg').textContent=e.message||String(e);}};}
 plan().catch(e=>$('gen').textContent='Failed: '+e.message);orders();overrides();
})();
