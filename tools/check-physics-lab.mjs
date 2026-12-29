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
const files=new Set(['index.html','lab.css','lab.js','signals.js','analysis.js','plots.js','format.js','experiment.js'])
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
  assert.equal(await js("el('summary').children.length"),4)
  for(const [w,h] of [[320,600],[360,780]]){
    await resize(w,h)
    assert.equal(await js("el('summary').scrollWidth<=el('summary').clientWidth"),true)
    assert.equal(await js("el('chart').height>160"),true)
  }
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

  const mixed={v:1,seq:1,title:'运动与温度',xName:'时间',xUnit:'s',running:false,
    x:Array.from({length:200},(_,i)=>i*.125),channels:['X','Y','温度','气压'].map((name,k)=>({
      name,unit:['m/s²','m/s²','℃','hPa'][k],
      values:Array.from({length:200},(_,i)=>[Math.sin(i/9),Math.cos(i/9),22.1+0.2*Math.sin(i/45),1003+0.1*i][k])
    }))}
  await js('InkLab.receive({...configure,frame:'+JSON.stringify(mixed)+'})')
  await js("window.graphKey=key=>el('chart').dispatchEvent(new KeyboardEvent('keydown',{key,bubbles:true}));graphKey('Home');graphKey('ArrowRight')")
  assert.match(await js("el('chart').getAttribute('aria-label')"),/0\.125 s/)
  assert.equal(await js("el('fit').hidden"),false)
  await screenshot('tablet-units')
  await js("graphKey('+');tap('insert')")
  assert.equal(await js("lastMessage('insert').dataset.x.length"),133)
  await js("graphKey('0');tap('insert')")
  assert.deepEqual(await js("lastMessage('insert').dataset.channels"),mixed.channels)
  assert.equal(await js("el('fit').hidden"),true)
  writeFileSync(join(report,'insert-units.png'),Buffer.from(await js("lastMessage('insert').png"),'base64'))
  await resize(360,700)
  const inside=await js("Array.from(el('series').children,b=>{const r=b.getBoundingClientRect();return r.left>=0&&r.right<=innerWidth&&r.height>=44&&b.clientWidth>=b.scrollWidth})")
  assert.deepEqual(inside,[true,true,true,true])
  assert.equal(await js("el('summary').offsetHeight"),0)
  assert.equal(await js("el('chart').height>=160"),true)
  await js("window.firstSeries=el('series').children[0];graphKey('Home')")
  assert.equal(await js("firstSeries.lastElementChild.textContent"),'0')
  await js("graphKey('0')")
  assert.equal(await js("firstSeries===el('series').children[0]"),true)
  await screenshot('phone-units')
  await js("el('series').children[2].click();tap('insert')")
  assert.deepEqual(await js("lastMessage('insert').dataset.channels.map(c=>c.name)"),['X','Y','气压'])

  const example = name => readFileSync(new URL('../shared/physics/examples/'+name+'.phyphox',import.meta.url),'utf8')
  async function openExample(name) {
    const event={type:'file',name:name+'.phyphox',content:example(name)}
    await js('InkLab.receive('+JSON.stringify(event)+')')
  }
  await resize(360,700)
  const starts=await js("sent.filter(e=>e.type==='start').length")
  await openExample('oscillator')
  assert.equal(await js("el('name').textContent"),'阻尼振动 · 数值模型')
  assert.equal(await js("el('graphs').children.length"),2)
  assert.equal(await js("sent.filter(e=>e.type==='start').length"),starts)
  await js("tap('insert')")
  assert.equal(await js("el('run').hidden&&el('state').textContent.startsWith('数值模型')"),true)
  assert.match(await js("el('summary').textContent"),/最大位移/)
  const numeric=await js("lastMessage('insert').dataset")
  assert.equal(numeric.x.length,801)
  assert.equal(numeric.x[800],8)
  assert.equal(numeric.channels[0].unit,'cm')
  assert(Math.abs(numeric.channels[0].values[20]-3*Math.exp(-.18*.2))<1e-8)
  await js("tap('settings');el('panel').querySelector('input').value='2';el('panel').querySelector('button.primary').click();tap('insert')")
  assert(Math.abs(await js("lastMessage('insert').dataset.channels[0].values[25]"))<1e-8)
  await js("el('graphs').children[1].click();tap('insert')")
  assert.equal(await js("lastMessage('insert').dataset.channels[0].unit"),'cm/s')
  assert(Math.abs(await js("lastMessage('insert').dataset.channels[0].values[0]")-12*Math.PI)<1e-7)
  assert.doesNotMatch(await js("el('summary').textContent"),/最大位移/)
  assert.match(await js("el('summary').textContent"),/速度/)
  assert.equal(await js("el('clear').title"),"重置参数")
  await screenshot('phone-velocity')
  await js("tap('statistics')")
  assert.equal(await js("el('panel').querySelectorAll('tr').length"),7)
  assert.match(await js("el('panel').textContent"),/cm\/s²/)
  await screenshot('phone-statistics')
  await js("tap('dismiss');tap('actions');[...el('panel').children].find(b=>b.textContent.includes('phyphox')).click()")
  const exported=await js("lastMessage('export')")
  assert.match(exported.name,/\.phyphox$/)
  assert.match(exported.content,/<container /)
  assert(!exported.content.includes('<sensor'))
  await js("tap('clear');el('panel').querySelector('button.primary').click();tap('insert')")
  assert(Math.abs(await js("lastMessage('insert').dataset.channels[0].values[0]")-7.5*Math.PI)<1e-7)
  await js('InkLab.receive('+JSON.stringify({...exported,type:'file'})+');tap("insert")')
  assert.equal(await js("el('run').hidden&&el('clear').hidden&&el('state').textContent.startsWith('本地数据')"),true)
  assert.equal(await js("lastMessage('insert').dataset.x.length"),801)
  assert(Math.abs(await js("lastMessage('insert').dataset.channels[0].values[0]")-12*Math.PI)<1e-7)
  await resize(1152,768)
  await openExample('acceleration')
  assert.equal(await js("el('name').textContent"),'合加速度与偏差')
  assert.equal(await js("sent.filter(e=>e.type==='start').length"),starts)
  await js("tap('run')")
  assert.equal(await js("el('state').textContent.startsWith('等待读数')"),true)
  assert.deepEqual(await js("lastMessage('start').sources"),['acceleration'])
  await js("InkLab.receive({type:'samples',source:'acceleration',run:lastMessage('start').run,rows:[[0,3,4,0],[.02,0,0,8],[.04,0,0,10],[.06,0,0,9]]})")
  await delay(230)
  await js("tap('run');el('graphs').children[1].click();tap('insert')")
  assert.equal(await js("lastMessage('insert').dataset.x.length"),4)
  assert(Math.abs(await js("lastMessage('insert').dataset.channels[0].values[0]")-(5-9.80665))<1e-8)
  await js("el('graphs').children[2].click();tap('insert')")
  assert.deepEqual(await js("lastMessage('insert').dataset.channels.map(c=>c.values[0])"),[3,4,0])
  await screenshot('tablet-imported')
  await js("tap('share');el('panel').querySelectorAll('button')[0].click()")
  await delay(80)
  await js("InkLab.receive({...configure,features:['insert','export','import','cloud']})")
  assert.equal(await js("lastMessage('share').enabled"),false)
  await js('InkLab.receive(configure)')
  assert.deepEqual(await js("InkExperiments.parse('<phyphox><input><sensor type=\"accelerometer\"/></input></phyphox>').spec.sources"),['acceleration'])
  const invalid=[
    '<!DOCTYPE x><phyphox/>','<phyphox><network/></phyphox>',
    '<phyphox><input><bluetooth/></input></phyphox>',
    '<phyphox><data-containers><container size="100000000">x</container></data-containers></phyphox>',
    '<phyphox><script>window.pwned=1</script></phyphox>',
    '<phyphox><analysis><formula formula="sqrt(1)"><output>missing</output></formula></analysis></phyphox>',
    '<phyphox><data-containers><container>a</container><container>a</container></data-containers></phyphox>',
    example('oscillator').replace('3*exp','document.write'),
    example('oscillator').replace('<ramp>','<unavailable>').replace('</ramp>','</unavailable>'),
    example('oscillator').replace('axis="y"','axis="z"'),
    example('oscillator').replace('size="801"','size="4.2"')
  ]
  for(const payload of invalid) {
    assert.equal(await js('(()=>{try{InkExperiments.parse('+JSON.stringify(payload)+');return false}catch(e){return true}})()'),true,payload.slice(0,120))
  }
  assert.equal(await js("typeof window.pwned"),'undefined')
  assert.equal(await js("sent.filter(e=>e.type==='start').length"),starts+1)
  assert.equal(await js("el('name').textContent"),'合加速度与偏差')
  console.log('PASS model, editable parameters, multi-view sensor math, XML round trip, sharing revocation, invalid definitions')
  await resize(360,700)
  const interactive=`<phyphox version="1.21">
<title>Scale test</title>
<translations><translation locale="zh_Hans"><title>比例尺测试</title><string original="Gain">增益</string><string original="Level">读数</string><string original="Reset">归一</string></translation></translations>
<data-containers>
  <container size="4" init="1,2,3,4">raw</container><container size="4">result</container>
  <container init="3">scale</container><container init="2">gain</container><container>lo</container><container>hi</container>
</data-containers>
<analysis onUserInput="true">
  <multiply><input keep="true">raw</input><input keep="true">gain</input><input keep="true">scale</input><output>result</output></multiply>
</analysis>
<views><view label="Lab"><grid>
  <value label="Level" unit="@meter_per_square_second" precision="2"><input>result</input></value>
  <value label="State"><input>gain</input><map max="1">Low</map><map>High</map></value>
  <graph label="Test" style="dots" unitY="@meter_per_square_second"><input axis="y">result</input></graph>
  <slider minValue="1" maxValue="5" stepSize="0.5" label="Scale"><output>scale</output></slider>
  <dropdown label="Gain" default="2"><output>gain</output><map value="1">One</map><map value="2">Two</map></dropdown>
  <slider type="range" minValue="0" maxValue="20" stepSize="1" label="Band"><output value="lowerValue">lo</output><output value="upperValue">hi</output></slider>
  <button label="Reset"><input type="value">1</input><input type="value">1</input><output>scale</output><output>gain</output></button>
</grid></view></views>
</phyphox>`
  await js("InkLab.receive({type:'file',name:'interactive.phyphox',content:"+JSON.stringify(interactive)+"})")
  assert.equal(await js("el('name').textContent"),'比例尺测试')
  assert.match(await js("el('summary').textContent"),/读数24\.00m\/s².*High/)
  assert.equal(await js("el('commands').textContent"),'归一')
  await js("tap('settings')")
  assert.equal(await js("el('panel').querySelector('select').getAttribute('aria-label')"),'增益')
  assert.deepEqual(await js("Array.from(el('panel').querySelectorAll('input[type=range]'),e=>e.value)"),['3','0','20'])
  await screenshot('phone-controls')
  await js("el('panel').querySelector('select').value='1';el('panel').querySelector('input').value='4.5';el('panel').querySelector('button.primary').click();tap('insert')")
  assert.deepEqual(await js("lastMessage('insert').dataset.channels[0].values"),[4.5,9,13.5,18])
  assert.equal(await js("lastMessage('insert').dataset.channels[0].unit"),'m/s²')
  assert.match(await js("el('summary').textContent"),/Low/)
  await js("el('commands').children[0].click();tap('insert')")
  assert.deepEqual(await js("lastMessage('insert').dataset.channels[0].values"),[1,2,3,4])
  assert.equal(await js("(()=>{const s=InkExperiments.parse("+JSON.stringify(interactive)+").spec,e=new InkExperiments.Engine(s,s.hints,false);try{e.changeControls([4,1,19,5]);return false}catch{return e.control(s.plan.controls[0])===3}})()"),true)
  for(const invalid of [interactive.replace('<button label="Reset">','<button><trigger>network</trigger>'),
      interactive.replace('<map value="2">','<map value="1">'),interactive.replace('maxValue="20"','maxValue="-1"')]){
    assert(await js('(()=>{try{InkExperiments.parse('+JSON.stringify(invalid)+');return false}catch{return true}})()'))
  }
  console.log('PASS translated experiment, nested grid, dropdown, range handles, units and local buttons')
  const eventSample=`<phyphox><title>Impact timing</title><data-containers>
    <container size="12" init="0,-1.5,1.75,0,0,1.25,0">samples</container>
    <container size="12">times</container>
    </data-containers><analysis><eventstream mode="aboveAbsolute">
      <input as="data">samples</input><input as="threshold" type="value">1</input>
      <input as="distance" type="value">2</input><output as="events">times</output>
    </eventstream></analysis><views><view label="Triggers">
      <graph labelY="Index"><input axis="y">times</input></graph>
    </view></views></phyphox>`
  const trace = doc => js('(()=>{const s=InkExperiments.parse('+JSON.stringify(doc)+').spec,'+
    'e=new InkExperiments.Engine(s,s.hints,false),out=e.view(96000).channels[0].values;'+
    'return [out.length,out[0],out.at(-1)]})()')
  assert.deepEqual(await trace(eventSample),[2,1,5])
  await assert.rejects(trace(eventSample.replace('aboveAbsolute','unknown')),/invalid/)
  const block = `<phyphox><title>Long analysis</title>
    <data-containers><container size="96000">raw</container></data-containers>
    <analysis><ramp><input as="start" type="value">0</input><input as="stop" type="value">95999</input>
      <output>raw</output></ramp></analysis></phyphox>`
  assert.deepEqual(await trace(block),[65536,30464,95999])
  await assert.rejects(trace(block.replace('96000','96001')),/budget/)
  console.log('PASS packet event timing and bounded two-second analysis windows')
  const clocks=`<phyphox><data-containers>
    <container>experiment</container><container>unix</container>
    <container>linear</container><container>base</container>
    </data-containers><analysis>
    <timer><output>experiment</output><output as="offset1970">unix</output></timer>
    <timer linearTime="true"><output as="out">linear</output><output as="offset1970">base</output></timer>
    </analysis></phyphox>`
  const timing=await js(`(()=>{
    const s=InkExperiments.parse(${JSON.stringify(clocks)}).spec,e=new InkExperiments.Engine(s,s.hints,false)
    const read=()=>{e.view();return Array.from(e.columns.values(),b=>b.current??null)}
    const start=read()
    e.resume(43,1800000000);e.tick(1.125)
    const first=read()
    e.pause(44.125);e.pause(46);e.resume(48.125,1800000010);e.tick(1.25)
    return [start,first,read()]
  })()`)
  assert.deepEqual(timing,[[0,null,0,null],[1.125,1800000000,1.125,1800000000],[1.25,1800000004,5.25,1800000000]])
  console.log('PASS local timers exclude or include pauses without reading wall time on import')
  const {checkLabViews}=await import('./check-lab-views.mjs')
  await checkLabViews(js,screenshot,resize,command)
  const {checkLabBluetooth}=await import('./check-lab-bluetooth.mjs')
  await checkLabBluetooth(js,screenshot,resize)
  const {checkLabSampling}=await import('./check-lab-sampling.mjs')
  await checkLabSampling(js)
  if(process.env.INKCANVAS_PHYPHOX_FIXTURES){
    const {checkLocalExperiments}=await import('./check-local-experiments.mjs')
    await checkLocalExperiments(js,process.env.INKCANVAS_PHYPHOX_FIXTURES)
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
