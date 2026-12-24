// Forecasts, accuracy and exceptions (read-only), under /data/cash/views/*.
(function(){const K=KTC,$=id=>document.getElementById(id);
 const n=v=>v==null?'–':Math.round(v).toLocaleString(), pct=v=>v==null?'–':(v*100).toFixed(0)+'%';
 const link=(id,name)=>`<a href="/Cash/Atm/${encodeURIComponent(id)}">${K.esc(name)}</a>`;
 const badge=(t,c)=>`<span class="sbadge ${c||'unknown'} text-nowrap">${K.esc(t)}</span>`;
 const kpi=(l,v,c)=>`<div class="kpi ${c||''}"><div class="l">${l}</div><div class="v">${v}</div><div class="d">&nbsp;</div></div>`;
 const load=async(url,draw)=>{try{const d=await K.api(url);$('gen').textContent='Computed '+K.local(d.generatedUtc);draw(d);}catch(e){$('gen').textContent='Failed: '+(e.message||e);}};
 // cells sort by the number in data-order, not by the formatted text
 const num=(v,f)=>`<td class="text-end num" data-order="${v==null?-1e18:v}">${(f||n)(v)}</td>`;
 const table=(head,rows,order)=>{if(jQuery.fn.DataTable.isDataTable('#tbl'))jQuery('#tbl').DataTable().destroy();
  if(head)$('tbl').querySelector('thead').innerHTML=head;$('tbl').querySelector('tbody').innerHTML=rows;K.table('#tbl',{order:order||[],searching:!head});};

 function forecasts(d){
  const first=new Date(d.firstDay.slice(0,10)+'T00:00:00');
  const day=i=>{const x=new Date(first);x.setDate(x.getDate()+i);return x;};
  const iso=x=>new Date(x-x.getTimezoneOffset()*60000).toISOString().slice(0,10);
  const label=i=>day(i).toLocaleDateString([], {weekday:'short',day:'numeric',month:'short'});
  $('fDate').min=iso(first);$('fDate').max=iso(day(d.days-30));$('fDate').value=iso(first);
  const fill=(id,all,values)=>$(id).innerHTML=`<option value="">${all}</option>`+[...new Set(values.filter(Boolean))].sort().map(v=>`<option>${K.esc(v)}</option>`).join('');
  fill('fClient','All clients',d.atms.map(a=>a.client));fill('fEmirate','All emirates',d.atms.map(a=>a.emirate));fill('fStatus','All cash statuses',d.atms.map(a=>a.status));fill('fPriority','All priorities',d.atms.map(a=>a.priority));
  // AED expected over [from, from+len) across the note values that have a figure; null when none has
  const sum=(notes,from,len)=>{const k=notes.filter(x=>x.dailyNotes);return k.length?k.reduce((t,x)=>t+x.denomination*x.dailyNotes.slice(from,from+len).reduce((s,v)=>s+v,0),0):null;};
  const source=a=>[...new Set(a.notes.map(x=>x.source))].map(K.esc).join(', ');
  function draw(){
   const view=$('fView').value,from=Math.max(0,Math.min(d.days-30,Math.round((new Date($('fDate').value+'T00:00:00')-first)/864e5)||0)),text=$('fText').value.trim().toLowerCase();
   const atms=d.atms.filter(a=>(!$('fClient').value||a.client===$('fClient').value)&&(!$('fEmirate').value||a.emirate===$('fEmirate').value)&&(!$('fStatus').value||a.status===$('fStatus').value)&&(!$('fPriority').value||a.priority===$('fPriority').value)&&(!text||(a.atmName+' '+a.atmId+' '+a.location).toLowerCase().includes(text)));
   const base=a=>`<tr><td>${link(a.atmId,a.atmName)}</td><td>${K.esc(a.client)}</td><td class="small">${K.esc(a.location)}<br><span class="text-muted">${K.esc(a.emirate)}</span></td>`;
   const th=cols=>'<tr><th>ATM</th><th>Client</th><th>Location</th>'+cols.map(c=>`<th class="text-end">${c}</th>`).join('')+'</tr>';
   let head,rows;
   if(view==='daily'||view==='weekly'||view==='monthly'){
    const periods=view==='daily'?[...Array(7)].map((_,i)=>[from+i,1,label(from+i)]):view==='weekly'?[...Array(4)].map((_,i)=>[from+i*7,7,'Week from '+label(from+i*7)]):[[from,30,'30 days from '+label(from)]];
    head=th(periods.map(p=>p[2]+' (AED)').concat(['Source']));
    rows=atms.map(a=>base(a)+periods.map(p=>num(sum(a.notes,p[0],p[1]))).join('')+`<td class="small">${source(a)}</td></tr>`).join('');
   }else if(view==='notes'){
    head=th(['Note value','Next day (notes)','7 days (notes)','30 days (notes)','Source']);
    const tot=(x,len)=>x.dailyNotes?x.dailyNotes.slice(from,from+len).reduce((s,v)=>s+v,0):null;
    rows=atms.flatMap(a=>a.notes.map(x=>base(a)+`<td class="text-end">AED${x.denomination}</td>`+num(tot(x,1))+num(tot(x,7))+num(tot(x,30))+`<td class="small">${K.esc(x.source)}</td></tr>`)).join('');
   }else{
    head=th(['Cash now (AED)','Cash status','Priority','Expected cash-out','Hours left']);
    rows=atms.map(a=>base(a)+num(a.cashNow)+`<td class="text-end">${badge(a.status,a.status==='Out'||a.status==='Critical'?'crit':a.status==='Warning'?'warn':a.status==='OK'?'ok':'')}</td><td class="text-end">${a.priority?badge(a.priority,a.priority==='P1'?'crit':a.priority==='P2'?'warn':'ok'):'–'}</td><td class="text-end" data-order="${a.cashoutUtc?Date.parse(a.cashoutUtc):9e15}">${a.cashoutUtc?K.local(a.cashoutUtc):'–'}</td>`+num(a.hoursToCashout)+'</tr>').join('');
   }
   table(head,rows,view==='cashout'?[[6,'asc']]:[]);
   const days=view==='daily'?7:30;
   $('chartTitle').textContent=`Expected withdrawals (AED) over ${days} days, ${atms.length} ATM(s)`;
   K.chart('cTotal',{type:'bar',data:{labels:[...Array(days)].map((_,i)=>label(from+i)),datasets:[{label:'AED',data:[...Array(days)].map((_,i)=>Math.round(atms.reduce((t,a)=>t+(sum(a.notes,from+i,1)||0),0))),backgroundColor:K.css('--accent')||'#3b82f6'}]},options:{plugins:{legend:{display:false}},maintainAspectRatio:false}});
  }
  ['fView','fClient','fEmirate','fStatus','fPriority','fDate'].forEach(i=>$(i).onchange=draw);$('fText').oninput=draw;draw();
 }
 function accuracy(d){
  const w=d.rows.filter(r=>r.workbook&&r.workbook.wape!=null), m=d.rows.filter(r=>r.modelWape!=null);
  const mid=a=>{if(!a.length)return null;const s=a.slice().sort((x,y)=>x-y);return s[Math.floor(s.length/2)];};
  $('kpis').innerHTML=kpi('ATMs compared with workbook',w.length)+kpi('Typical workbook error',pct(mid(w.map(r=>r.workbook.wape))))+kpi('ATMs with a model back-test',m.length)+kpi('Typical model error',pct(mid(m.map(r=>r.modelWape))))+kpi('Days compared (max)',d.window)+kpi('Typical next-day error (recorded)',pct(mid(d.rows.filter(r=>r.recorded&&r.recorded.wape!=null).map(r=>r.recorded.wape))));
  table(null,d.rows.map(r=>`<tr><td>${link(r.atmId,r.atmName)}</td><td>${K.esc(r.client)}</td>${num(r.workbook?.wape,pct)}${num(r.workbook?.bias,pct)}${num(r.workbook?.days)}${num(r.modelWape,pct)}${num(r.modelHistoryDays)}${num(r.recorded?.wape,pct)}${num(r.recorded?.days)}</tr>`).join(''),[[2,'desc']]);
 }
 function exceptions(d){
  const c=s=>d.items.filter(i=>i.severity===s).length;
  $('kpis').innerHTML=kpi('Critical',c('Critical'),c('Critical')?'crit':'')+kpi('Warning',c('Warning'),c('Warning')?'warn':'')+kpi('For information',c('Info'));
  table(null,d.items.map(i=>`<tr><td data-order="${{Critical:0,Warning:1,Info:2}[i.severity]}">${badge(i.severity,i.severity==='Critical'?'crit':i.severity==='Warning'?'warn':'')}</td><td>${K.esc(i.type)}</td><td>${link(i.atmId,i.atmName)}</td><td class="small">${K.esc(i.detail)}</td></tr>`).join(''),[[0,'asc']]);
 }
 const page=location.pathname.split('/').pop().toLowerCase();
 if(page==='forecasts')load('/data/cash/views/forecast',forecasts);
 else if(page==='accuracy')load('/data/cash/views/accuracy',accuracy);
 else load('/data/cash/views/exceptions',exceptions);
})();
