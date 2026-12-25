'use strict'
const $=id=>document.getElementById(id), v=document.querySelector('video')
const btn=(parent,text,fn,cls='')=>{
 const el=document.createElement('button')
 el.className=cls
 el.textContent=text
 el.onclick=fn
 parent.appendChild(el)
 return el
}
const tags=['脚步','重心','手型','时机','触球点','收势','球路','镜头不清','分类不符']
let db, skill, idx, item, key, grade, picks, pending=false, queue=Promise.resolve(true), zoom=false
const labels=['good','maybe','no']
const byKey=k=>db.labels[k]?.label||''
const current=id=>byKey(skill.id+'|'+id)
const secs=n=>Number(n).toFixed(2)+' s'
function status(msg,error=false){$('state').textContent=msg;$('state').className=error?'error':''}
function renderList(){
 let q=$('search').value.trim().toLowerCase(),group='',list=$('nav')
 const offset=list.scrollTop
 list.replaceChildren()
 for(const s of db.skills){
  if(!(s.group+s.id+s.name).toLowerCase().includes(q))continue
  if(group!==s.group){
   let h=document.createElement('h3')
   h.textContent=group=s.group
   list.appendChild(h)
  }
  let b=btn(list,s.name,()=>go(s),s===skill?'on':'')
  let n=document.createElement('span')
  n.textContent=s.clips.filter(id=>byKey(s.id+'|'+id)).length+'/'+s.clips.length
  b.appendChild(n)
 }
 list.scrollTop=offset
}
function scores(){
 const marked=db.skills.flatMap(s=>s.clips.map(id=>byKey(s.id+'|'+id)))
 $('counter').textContent='已标 '+marked.filter(Boolean).length+' / '+marked.length+'　·　标准参考 '+marked.filter(x=>x==='good').length
 $('total').textContent=db.skills.length+' 项'
 $('progress').textContent='本项已标 '+skill.clips.filter(current).length+' / '+skill.clips.length
 $('stats').textContent='标准 '+skill.clips.filter(i=>current(i)==='good').length+'　·　↗ 需联网'
 $('slots').replaceChildren()
 skill.clips.forEach((id,i)=>{
  let c=db.clips[id]
  let b=btn($('slots'),String(i+1).padStart(2,'0'),()=>go(skill,i),
      current(id)+(i===idx?' on':'')+(!c.available?' external':''))
  b.title=(c.available?'本地片段':'原站')+' · '+c.note
 })
 renderList()
}
function form(){
 for(const b of document.querySelectorAll('[data-g]')){
  b.classList.toggle('on',b.dataset.g===grade)
  b.setAttribute('aria-pressed',b.dataset.g===grade)
 }
 $('tags').replaceChildren()
 for(const t of tags)btn($('tags'),t,()=>{
  if(picks.has(t))picks.delete(t);else picks.add(t)
  form();save()
 },picks.has(t)?'on':'')
}
function save(){
 pending=true
 const rec={key,label:grade,tags:[...picks],note:$('note').value,
            cue:$('moment').value===''?null:Number($('moment').value)}
 status('正在保存…')
 queue=queue.then(async()=>{
  try{
   const res=await fetch('/api/mark',{method:'POST',headers:{'Content-Type':'application/json','X-Review':db.token},body:JSON.stringify(rec)})
   if(!res.ok)throw Error(res.status)
   db.labels[rec.key]=await res.json()
   pending=false
   scores()
   status('已保存到本机'+(!rec.label?' · 尚未评价':''))
   return true
  }catch(e){
   pending=true
   status('保存失败，请检查本地服务、秒数及磁盘后重试',true)
   return false
  }
 })
 return queue
}
function nextOpen(s,from=-1){
 for(let j=1;j<=s.clips.length;j++){
  let pos=(from+j)%s.clips.length
  if(!byKey(s.id+'|'+s.clips[pos]))return pos
 }
 return -1
}
async function go(s,i){
 if(!(await queue))return
 if(!s.clips.length){status('此项暂时没有可看的候选',true);return}
 skill=s
 idx=i===undefined?Math.max(0,nextOpen(s)):(i+s.clips.length)%s.clips.length
 item=db.clips[s.clips[idx]]
 key=s.id+'|'+item.id
 const raw=db.labels[key]||{}
 grade=raw.label||''
 picks=new Set(raw.tags||[])
 $('note').value=raw.note||''
 $('moment').value=raw.cue??''
 status(raw.utc?'已保存 · '+new Date(raw.utc).toLocaleString():'评价后自动保存')
 $('sub').textContent=s.group+'　/　'+s.id
 $('name').textContent=s.name
 $('pos').textContent=(idx+1)+' / '+s.clips.length
 $('focus').textContent=s.focus
 $('hint').textContent=item.available?item.note:item.limited?'自动检查返回 403。若原站无法播放，请标待定。':'请核对动作和方向，记录原片秒数。若原站限制播放，可选待定。'
 $('credit').textContent=item.source+(item.at==null?'':'　·　原片约 '+secs(item.at))
 $('kind').textContent=item.available?(item.uncertain?'本地 · 待核对':'比赛切片'):(item.limited?'访问受限':'原站 · 待核对')
 $('source').href=item.url
 $('web').hidden=!!item.available
 $('tools').hidden=v.hidden=!item.available
 $('now').disabled=!item.available
 $('stage').querySelector('iframe')?.remove()
 v.pause()
 v.removeAttribute('src')
 v.load()
 setZoom(false)
 if(item.available){
  v.src='/media/'+item.file.split('/').map(encodeURIComponent).join('/')
  v.defaultPlaybackRate=+ $('speed').value
  v.playbackRate=v.defaultPlaybackRate
  v.play().catch(()=>{})
 }else{
  $('webtext').textContent=item.note
  const link=new URL(item.url)
  const yt=link.hostname.endsWith('youtube.com')?(link.searchParams.get('v')||link.pathname.split('/shorts/')[1]?.split('/')[0]):null
  const bv=link.hostname.endsWith('bilibili.com')?link.pathname.match(/BV[a-z0-9]+/i)?.[0]:null
  let src=''
  if(yt&&/^[\w-]{11}$/.test(yt))src='https://www.youtube-nocookie.com/embed/'+yt+'?mute=1&start='+Math.floor(raw.cue??item.at??0)
  if(bv)src='https://player.bilibili.com/player.html?bvid='+bv+'&page='+(Number(link.searchParams.get('p'))||1)+'&autoplay=0&muted=1&danmaku=0'
  $('embed').textContent=src?'在这里播放':'打开原站视频 ↗'
  $('embed').onclick=()=>{
   if(!src){$('source').click();return}
   const f=document.createElement('iframe')
   f.src=src;f.title='原站播放器';f.allowFullscreen=true
   f.referrerPolicy='strict-origin-when-cross-origin'
   $('stage').appendChild(f);$('web').hidden=true
  }
 }
 scores();form()
 const active=$('nav').querySelector('.on')
 if(active){
  const nav=$('nav'), box=active.getBoundingClientRect(), pane=nav.getBoundingClientRect()
  if(box.top<pane.top || box.bottom>pane.bottom)nav.scrollTop+=box.top-pane.top-20
 }
}
function setZoom(z){
 zoom=z
 v.style.transformOrigin=((item?.x??.5)*100)+'% '+((item?.y??.5)*100)+'%'
 v.style.transform=z?'scale(2.2)':'none'
 $('zoom').textContent=z?'全景':'放大'
}
function toggle(){if(!v.hidden){if(v.paused)v.play().catch(()=>{});else v.pause()}}
v.onplay=()=>$('play').textContent='暂停'
v.onpause=()=>$('play').textContent='播放'
v.ontimeupdate=()=>{
 $('seek').max=v.duration||1;$('seek').value=v.currentTime
 $('time').textContent=secs(v.currentTime)
}
v.onerror=()=>{if(v.getAttribute('src'))status('本地视频无法解码，请打开原站。',true)}
v.onclick=$('play').onclick=toggle
$('zoom').onclick=()=>setZoom(!zoom)
$('seek').oninput=e=>{v.pause();v.currentTime=+e.target.value}
$('cue').onclick=()=>{v.pause();v.currentTime=Number($('moment').value||item.cue||0)}
$('speed').onchange=e=>v.playbackRate=+e.target.value
$('now').onclick=()=>{$('moment').value=v.currentTime.toFixed(2);save()}
$('moment').onchange=$('note').onchange=save
$('note').oninput=$('moment').oninput=()=>{pending=true;status('编辑中，移开焦点即可保存')}
for(const b of document.querySelectorAll('[data-g]'))b.onclick=()=>{grade=b.dataset.g;form();save()}
$('clear').onclick=()=>{grade='';form();save()}
$('prev').onclick=()=>go(skill,idx-1)
$('next').onclick=()=>go(skill,idx+1)
$('unmarked').onclick=async()=>{
 if(!(await queue))return
 for(let j=0;j<db.skills.length;j++){
  const s=db.skills[(db.skills.indexOf(skill)+j)%db.skills.length]
  const i=nextOpen(s,j===0?idx:-1)
  if(i>=0){go(s,i);return}
 }
 status('所有项目已标注')
}
$('save').onclick=async()=>{
 if(!grade){status('请先选择本条评价',true);return}
 if(await save())go(skill,idx+1)
}
$('search').oninput=renderList
$('download').onclick=async()=>{
 if(!await queue)return
 const rows=Object.values(db.labels).filter(r=>r.label==='good'&&db.clips[r.clip]?.url===r.url&&db.clips[r.clip].mediaHash==r.mediaHash)
 const url=URL.createObjectURL(new Blob([JSON.stringify(rows,null,2)],{type:'application/json'}))
 const a=document.createElement('a')
 a.download='ProjectVolley-'+Date.now()+'.json';a.href=url;a.click()
 setTimeout(()=>URL.revokeObjectURL(url),2000)
}
window.addEventListener('beforeunload',e=>{if(pending){e.preventDefault();e.returnValue=''}})
window.addEventListener('keydown',e=>{
 if(!key||e.repeat||e.ctrlKey||e.metaKey||e.altKey||/TEXTAREA|INPUT|SELECT/.test(e.target.tagName))return
 if(!v.hidden && (e.code==='Comma'||e.code==='Period')){
  e.preventDefault()
  v.pause()
  v.currentTime=Math.max(0,v.currentTime+(e.code==='Comma'?-1:1)/item.fps)
  return
 }
 const op={'ArrowRight':'next','ArrowLeft':'prev','Enter':'save',' ':'play'}
 const el=op[e.key]?$(op[e.key]):document.querySelectorAll('[data-g]')[Number(e.key)-1]
 if(el){e.preventDefault();el.click()}
})
async function init(){
 try{
  db=await(await fetch('/api/catalog')).json()
  for(const [id,r] of Object.entries(db.labels)){
   const clip=db.clips[r.clip]
   if(!clip || r.url!==clip.url || clip.mediaHash!=r.mediaHash)delete db.labels[id]
  }
  $('banner').hidden=true
  await go(db.skills.find(s=>nextOpen(s)>=0)||db.skills[0],undefined)
 }catch(e){$('banner').hidden=false;$('banner').textContent='请用同目录的「打开标注台.cmd」启动，并保留本地服务窗口。'}
}
init()
