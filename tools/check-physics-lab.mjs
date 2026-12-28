// Run against the production offline assets with an isolated Chromium profile and a synthetic native bridge.
import assert from 'node:assert/strict'
import { spawn } from 'node:child_process'
import { once } from 'node:events'
import { existsSync, mkdtempSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { createServer } from 'node:http'
import { tmpdir } from 'node:os'
import { join, resolve, dirname } from 'node:path'
import { setTimeout as delay } from 'node:timers/promises'
import { fileURLToPath } from 'node:url'

const root=fileURLToPath(new URL('../harmony/entry/src/main/resources/rawfile/physics/',import.meta.url))
const report=fileURLToPath(new URL('../artifacts/current-mobile-ux/physics/',import.meta.url))
const browser=process.argv[2] || ['C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
  'C:/Program Files/Google/Chrome/Application/chrome.exe','/usr/bin/chromium'].find(existsSync)
assert(browser,'Pass an Edge/Chrome executable as the first argument')
const files=new Set(['index.html','lab.css','lab.js','signals.js','experiment.js'])
mkdirSync(report,{recursive:true})
const server=createServer((req,res)=>{
  const name=req.url.slice(1)
  if(!files.has(name)){res.writeHead(404).end();return}
  res.setHeader('Content-Type',name.endsWith('.js')?'text/javascript':name.endsWith('.css')?'text/css':'text/html; charset=utf-8')
  res.end(readFileSync(join(root,name)))
})
server.listen(0,'127.0.0.1')
await once(server,'listening')
const temp=resolve(tmpdir()),profile=mkdtempSync(join(temp,'ink-lab-browser-'))
const child=spawn(browser,['--headless=new','--no-first-run','--no-default-browser-check',
  '--disable-background-networking','--disable-sync','--disable-extensions','--disable-component-update',
  '--disable-default-apps','--no-proxy-server','--remote-debugging-address=127.0.0.1','--remote-debugging-port=0',
  '--user-data-dir='+profile,'about:blank'],{windowsHide:true,stdio:'ignore'})
let socket
try {
  const file=join(profile,'DevToolsActivePort')
  for(let i=0;i<200&&!existsSync(file);i++)await delay(75)
  assert(existsSync(file),'Browser did not start')
  const port=Number(readFileSync(file,'utf8').split('\n')[0])
  const targets=await (await fetch('http://127.0.0.1:'+port+'/json/list')).json()
  const target=targets.find(t=>t.url==='about:blank'&&t.type==='page')
  assert(target)
  socket=new WebSocket(target.webSocketDebuggerUrl)
  await once(socket,'open')
  let serial=0
  const errors=[],pending=new Map()
  socket.onmessage=event=>{
    const r=JSON.parse(event.data)
    if(r.method==='Runtime.exceptionThrown')errors.push(r.params.exceptionDetails.exception?.description || r.params.exceptionDetails.text)
    if(!pending.has(r.id))return
    pending.get(r.id)(r)
    pending.delete(r.id)
  }
  function command(method,params={}){
    const id=++serial
    return new Promise((ok,fail)=>{
      const timeout=setTimeout(()=>fail(new Error('Chromium did not reply to '+method)),15000)
      pending.set(id,r=>{clearTimeout(timeout);if(r.error)fail(Error(r.error.message));else ok(r.result)})
      socket.send(JSON.stringify({method,params,id}))
    })
  }
  async function js(expression){
    const result=await command('Runtime.evaluate',{expression,awaitPromise:true,returnByValue:true})
    if(result.exceptionDetails)throw Error(result.exceptionDetails.exception?.description||result.exceptionDetails.text)
    return result.result.value
  }
  const screenshot=async name=>{
    const {data}=await command('Page.captureScreenshot',{format:'png',captureBeyondViewport:false})
    writeFileSync(join(report,name+'.png'),Buffer.from(data,'base64'))
  }
  const resize=async (width,height)=>{
    await command('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:true})
    await delay(130)
  }
  await command('Runtime.enable')
  await command('Page.enable')
  const setup=()=>{
    window.sent=[]
    window.configure={type:'configure',locale:'zh-Hans',dark:false,sources:['acceleration','gyro','linear','audio','pressure','light'],
      features:['insert','import','export','cloud','lab','tone'],frame:null}
    window.InkLabHost={postMessage:s=>{
      const e=JSON.parse(s)
      window.sent.push(e)
      if(e.type==='ready')window.InkLab.receive(window.configure)
      if(e.type==='share')setTimeout(()=>window.InkLab.receive({type:'sharing',enabled:e.enabled}),0)
    }}
    window.el=id=>document.getElementById(id)
    window.tap=id=>el(id).click()
    window.chooseExperiment=name=>Array.from(document.querySelectorAll('#listing button')).find(b=>b.querySelector('.title').textContent===name).click()
    window.lastMessage=type=>window.sent.filter(e=>e.type===type).at(-1)
  }
  await command('Page.addScriptToEvaluateOnNewDocument',{source:'('+setup.toString()+')()'})
  await resize(360,780)
  await command('Page.navigate',{url:'http://127.0.0.1:'+server.address().port+'/index.html'})
  for(let i=0;i<70&&!(await js('!!window.InkLab'));i++)await delay(80)
  assert.deepEqual(errors,[])
  assert(await js("!!lastMessage('ready')"))
  assert.equal(await js("document.querySelectorAll('#listing button').length"),40)
  assert.equal(await js("getComputedStyle(document.querySelector('article')).display"),'none')
  await screenshot('phone-catalog')
  await js("chooseExperiment('单摆'); tap('run')")
  assert.deepEqual(await js("lastMessage('start').sources"),['gyro'])
  await js("InkLab.receive({type:'samples',run:99,source:'gyro',rows:[[1,99,99,99]]})")
  await delay(190)
  assert.equal(await js("el('blank').hidden"),false)
  await js("InkLab.receive({type:'samples',run:lastMessage('start').run,source:'gyro',rows:Array.from({length:501},(_,i)=>[i/50,Math.sin(2*Math.PI*i/70),0,0])})")
  await delay(280)
  assert.equal(await js("el('blank').hidden"),true)
  await screenshot('phone-pendulum')
  await js("tap('run');tap('share');el('panel').querySelector('button').click()")
  await delay(140)
  assert.equal(await js("lastMessage('share').frame.x.length<=256"),true)
  assert.equal(await js("lastMessage('share').target"),'lab')
  await js("tap('share');tap('insert')")
  assert.equal(await js("lastMessage('insert').png.startsWith('iVBORw0KGgo')"),true)
  assert.equal(await js("lastMessage('insert').frame.running"),false)
  assert.equal(await js("lastMessage('share').enabled"),false)
  assert.equal(await js("lastMessage('insert').dataset.x.length"),501)
  assert.equal(await js("lastMessage('insert').frame.x.length<=256 && !('dataset' in lastMessage('share'))"),true)
  await resize(1200,780)
  await screenshot('tablet-pendulum')
  await js("chooseExperiment('加速度（含重力）'); tap('run');InkLab.receive({type:'samples',run:lastMessage('start').run,source:'acceleration',rows:Array.from({length:300},(_,i)=>[i/50,2*Math.sin(i/17),1.5*Math.cos(i/13),9.81+Math.sin(i/9)])})")
  await delay(200)
  await js("el('series').children[2].click();el('series').children[3].click();tap('share');el('panel').querySelectorAll('button')[1].click()")
  await delay(520)
  assert.deepEqual(await js("lastMessage('frame').frame.channels.map(c=>c.name)"),['X','Y'])
  await screenshot('tablet-share')
  await js("InkLab.receive({type:'pause'})")
  assert.equal(await js("lastMessage('share').enabled"),false)
  assert.equal(await js("lastMessage('stop').run===lastMessage('start').run"),true)
  await js("InkLab.receive({type:'file',name:'synthetic.csv',content:'time [s],x [m]\\n0,1\\n1,3\\n2,1'})")
  await js("tap('actions');[...el('panel').children].find(b=>b.textContent.includes('XLSX')).click()")
  const xlsx=Buffer.from(await js("lastMessage('export').base64"),'base64')
  assert.equal(xlsx.toString('ascii',0,2),'PK')
  writeFileSync(join(report,'chart.xlsx'),xlsx)
  await js("InkLab.receive({type:'configure',locale:'en-US',dark:true,sources:[],features:['insert']});tap('run');chooseExperiment('Gyroscope')")
  assert.equal(await js("el('run').disabled"),true)
  await js("tap('example')")
  await resize(320,600)
  await screenshot('phone-dark-example')
  await js("tap('insert');window.saved=lastMessage('insert')")
  assert.equal(await js("saved.dataset.x.length===801 && saved.frame.x.length<=256"),true)
  await js("InkLab.receive({...configure,frame:saved.frame,dataset:saved.dataset});tap('insert')")
  assert.equal(await js("JSON.stringify(lastMessage('insert').dataset.channels)===JSON.stringify(saved.dataset.channels)"),true)
  assert.equal(await js("lastMessage('insert').dataset.x.length"),801)
  await js("InkLab.receive({...configure,frame:saved.frame});tap('insert')")
  assert.equal(await js("lastMessage('insert').dataset.x.length===saved.frame.x.length"),true)
  await js("InkLab.receive({...configure,frame:saved.frame,dataset:saved.dataset})")
  for(const [w,h] of [[320,600],[640,320],[800,500],[1280,800]]){
    await resize(w,h)
    const metrics=await js("['chart','back','run','insert'].map(id=>{let r=el(id).getBoundingClientRect();return [id,r.x,r.y,r.width,r.height]})")
    for(const [label,x,y,width,height] of metrics) {
      assert(x>=0&&y>=0&&x+width<=w+1&&y+height<=h+1&&width>20&&height>20,JSON.stringify({w,h,label,x,y,width,height}))
    }
  }
  assert.deepEqual(errors,[])
  console.log('PASS phone and tablet · start/stop, stale events, measurement, consent, visible channels, pause, insert, CSV → XLSX, unsupported hardware')
} finally {
  socket?.close()
  if(child.exitCode===null&&child.pid){const exit=once(child,'exit');child.kill();await exit}
  server.closeAllConnections();server.close()
  assert.equal(dirname(profile),temp)
  assert(profile.startsWith(join(temp,'ink-lab-browser-')))
  rmSync(profile,{recursive:true,force:true,maxRetries:6,retryDelay:180})
}
