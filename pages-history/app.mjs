const $=id=>document.getElementById(id);const fmt=v=>v===null?'∅':String(v);
const el=(tag,text,cls)=>{const e=document.createElement(tag);if(text!==undefined)e.textContent=text;if(cls)e.className=cls;return e};
let cases=[];
function show(i){const c=cases[i];if(!c)return;for(const id of ['ops','timeline','witness'])$(id).replaceChildren();
for(const [j,o] of c.ops.entries()){const action=o.method+(o.argument===null?'':(' '+o.argument));const tr=el('tr');for(const s of [action,o.start+' → '+o.end,fmt(o.result)])tr.append(el('td',s));$('ops').append(tr);
const row=el('div',undefined,'row'),rail=el('div',undefined,'rail'),bar=el('span',String(j+1),'bar');bar.style.setProperty('--left',o.start/8*100+'%');bar.style.setProperty('--width',(o.end-o.start)/8*100+'%');bar.setAttribute('aria-label',action+' from '+o.start+' to '+o.end);rail.append(bar);row.append(el('span','Actor '+o.actor),rail);$('timeline').append(row)}
$('verdict').textContent=c.isLinearizable?'Linearizable':'No valid order';$('verdict').classList.toggle('bad',!c.isLinearizable);$('detail').textContent=c.detail??'One order that respects both the recorded results and real-time precedence:';
for(const id of c.witnessOrder??[]){const o=c.ops[id-1];$('witness').append(el('li',o.method+(o.argument===null?'':(' '+o.argument))+' → '+fmt(o.result)));}
$('status').textContent='Native receipt: '+c.id}
$('case').addEventListener('change',()=>show(Number($('case').value)));$('reset').addEventListener('click',()=>{$('case').value='0';show(0)});
try{const r=await fetch('cases.json');if(!r.ok)throw Error('HTTP '+r.status);cases=await r.json();if(cases.length!==18)throw Error('Incomplete receipt set');for(const [i,c] of cases.entries()){const o=el('option',c.kind+' / '+c.timing+' / observed '+c.ops[2].result);o.value=String(i);$('case').append(o)}$('case').disabled=false;$('reset').disabled=false;show(0)}catch(e){$('status').textContent='Native receipt unavailable: '+e.message}
