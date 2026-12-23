(function(){
 const K=window.KTC, $=id=>document.getElementById(id);
 async function send(commit){
  const file=$('wbFile').files[0]; if(!file){K.toast('Choose the workbook first.','warn');return;}
  const body=new FormData(); body.append('file',file); body.append('commit',commit);
  $('wbCheck').disabled=$('wbImport').disabled=true; $('wbResult').textContent=commit?'Importing…':'Checking…';
  try{
   const r=await K.api('/data/cash/workbook',{method:'POST',body});
   const rows=r.issues.map(i=>`<tr><td class="text-end num">${i.row}</td><td>${K.esc(i.atm)}</td><td>${i.rejected?'<span class="sbadge crit">Rejected</span>':'<span class="sbadge warn">Note</span>'}</td><td>${K.esc(i.message)}</td></tr>`).join('');
   $('wbResult').innerHTML=`<div class="alert ${r.saved?'alert-success':'alert-secondary'} py-2 small mb-2">${r.saved?'<b>Imported.</b> Press Recalculate on the Cash Forecasting page to apply it.'+(r.pendingLoadings?` ${r.pendingLoadings} current load(s) are waiting on <a href="/Cash/Loadings">Loading confirmation</a>.`:''):'<b>Checked only; nothing saved.</b>'}
     ${r.rowsRead} row(s) read, ${r.matched} matched to a portal ATM (${r.withRates} with a usage rate), ${r.rejected} rejected. ${r.portalAtmsWithoutRow} portal ATM(s) have no usable row.</div>`
    +(rows?`<table class="table table-sm small"><thead><tr><th class="text-end">Row</th><th>ATM</th><th>Result</th><th>Why</th></tr></thead><tbody>${rows}</tbody></table>`:'');
   $('wbImport').disabled=r.saved||r.matched===0;
  }catch(e){$('wbResult').textContent='';K.toast(e.message||String(e),'error');}
  finally{$('wbCheck').disabled=false;}
 }
 $('wbCheck').onclick=()=>send(false);
 $('wbImport').onclick=()=>send(true);
 $('wbFile').onchange=()=>{$('wbImport').disabled=true;$('wbResult').textContent='';};
})();
