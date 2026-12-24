(function(){
 const K=window.KTC, $=id=>document.getElementById(id);
 let rows=[], current=null, table=null;
 const num=v=>v==null?'':v;
 const value=id=>$(id).value.trim()===''?null:Number($(id).value);
 async function load(){
  rows=await K.api('/data/cash/atm-settings');
  if(table){table.destroy();}
  $('tbl').tBodies[0].innerHTML=rows.map((r,i)=>`<tr><td>${K.esc(r.atmName)}</td><td>${K.esc(r.client)}</td><td>${[r.neverOrder&&'Never order',r.alwaysAdd&&'Always add',r.isTg&&'TG'].filter(Boolean).join(', ')}</td>
   <td class="text-end num">${num(r.max100)}</td><td class="text-end num">${num(r.max500)}</td><td class="text-end num">${num(r.max1000)}</td><td>${K.esc(r.deliverySlot||'')}</td><td>${K.esc(r.location||'')}</td><td>${K.esc(r.emirate||'')}</td><td>${K.esc(r.updatedBy||'')}</td>
   <td><button type="button" class="btn btn-sm btn-link p-0" data-i="${i}">Edit</button></td></tr>`).join('');
  table=jQuery('#tbl').DataTable({pageLength:25,stateSave:true});
 }
 function edit(r){
  current=r; $('eName').textContent=r.atmName;
  $('eNever').checked=r.neverOrder; $('eAlways').checked=r.alwaysAdd; $('eTg').checked=r.isTg;
  $('e100').value=num(r.max100); $('e500').value=num(r.max500); $('e1000').value=num(r.max1000);
  $('eSlot').value=r.deliverySlot||''; $('eLoc').value=r.location||''; $('eEm').value=r.emirate||'';
  $('edit').classList.remove('d-none'); $('edit').scrollIntoView({block:'nearest'});
 }
 $('tbl').addEventListener('click',e=>{const b=e.target.closest('button[data-i]'); if(b)edit(rows[b.dataset.i]);});
 $('eCancel').onclick=()=>$('edit').classList.add('d-none');
 $('eSave').onclick=async()=>{
  try{
   await K.api('/data/cash/atm-settings/'+encodeURIComponent(current.atmId),{json:{neverOrder:$('eNever').checked,alwaysAdd:$('eAlways').checked,isTg:$('eTg').checked,
    deliverySlot:$('eSlot').value,max100:value('e100'),max500:value('e500'),max1000:value('e1000'),location:$('eLoc').value,emirate:$('eEm').value}});
   $('edit').classList.add('d-none'); K.toast('Saved. Press Recalculate on the Cash Forecasting page to apply it.'); await load();
  }catch(e){K.toast(e.message||String(e),'error');}
 };
 load().catch(e=>K.toast(e.message||String(e),'error'));
})();
