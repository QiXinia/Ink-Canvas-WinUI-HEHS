import assert from 'node:assert/strict'
import {setTimeout as delay} from 'node:timers/promises'
import {readFileSync} from 'node:fs'

// Exercise the production browser UI with a synthetic host. No BLE permission,
// pairing, device access or network is needed to run this suite.
export async function checkLabBluetooth(js,screenshot,resize) {
  const xml=readFileSync(new URL('../shared/physics/examples/environment.phyphox',import.meta.url),'utf8')
  const parse=doc=>js('InkExperiments.parse('+JSON.stringify(doc)+').spec.bleMetric')
  for (const bad of [
    xml.replace('mode="poll"','mode="notification"'),xml.replace('rate="1"','rate="10"'),
    xml.replace('0000181a','0000180a'),xml.replace('00002a6e','00002a6d'),
    xml.replaceAll('00002a6e','00002a6f'),xml.replaceAll('00002a6e','00002a00'),
    xml.replace('int16LittleEndian','int16BigEndian'),xml.replace('extra="time"','extra="bad"'),
    xml.replace('>time</output>','>raw</output>'),xml.replace('extra="time"','conversion="int16LittleEndian"'),
    ...['id','name','nameRegex','address','mtu','autoConnect','subscribeOnStart'].map(k=>xml.replace('mode="poll"',k+'="x" mode="poll"')),
    xml.replace('extra="time"','offset="1" extra="time"'),
    xml.replace('</bluetooth>','<config char="00002a6e-0000-1000-8000-00805f9b34fb">12</config></bluetooth>'),
    xml.replace('</input>','<sensor type="temperature"><output>time</output></sensor></input>'),
    xml.replace('</input>','</input><output><bluetooth/></output>'),
    xml.replace('</input>','</input><network/>'),xml.replace('</input>','</input><script/>'),
    xml.replace('</input>','</input><output><flashlight/></output>'),
    xml.replace('<title>', '<title><bluetooth/>')
  ])await assert.rejects(parse(bad),/invalid|unsupported/)
  const variants=[
    [xml,'temperature',[-9.82,0,22.5],[-982,0,2250]],
    [xml.replaceAll('2a6e','2a6f').replace('int16LittleEndian','uInt16LittleEndian'),'humidity',[0,44.23,100],[0,4423,10000]],
    [xml.replaceAll('2a6e','2a6d').replace('int16LittleEndian','uInt32LittleEndian').replace('0.01','0.001'),'pressure',[980.623,1013.25,2147483.648],[980623,1013250,2147483648]]
  ]
  for(const [doc,metric,values,raw] of variants){
    const result=await js('(()=>{const s=InkExperiments.parse('+JSON.stringify(doc)+').spec,e=new InkExperiments.Engine(s,s.hints,false);'+
      'e.ingest("bluetooth",'+JSON.stringify(values.map((v,i)=>[i,v]))+');const a=e.view();return [s.bleMetric,s.hints.rate,a.x,a.channels[0].values,e.columns.get("raw").ring.tail()]})()')
    assert.deepEqual(result.slice(0,3),[metric,1,[0,1,2]])
    assert.deepEqual(result[4],raw)
    assert.deepEqual(result[3].map(n=>Number(n.toFixed(3))),values)
  }
  const starts=await js("sent.filter(e=>e.type==='start').length")
  const receive=e=>js('InkLab.receive('+JSON.stringify(e)+')')
  await resize(360,740)
  await js("InkLab.receive({...configure,sources:[],locale:'zh-Hans',dark:false});tap('dismiss')")
  await receive({type:'file',name:'temperature.phyphox',content:xml})
  assert.equal(await js("el('run').disabled && !el('open-recording').hidden"),true)
  await receive({type:'file',name:'temperature.csv',content:'time [s],T [°C]\n8,-9.82\n9,0\n10,22.5'})
  await js("tap('recording');el('panel').querySelector('.primary').click()")
  await delay(200)
  assert.match(await js("el('state').textContent"),/文件分析/)
  await js("tap('insert')")
  const local=await js("lastMessage('insert').dataset")
  assert.deepEqual(local.channels[0].values,[-9.82,0,22.5])
  assert.equal(local.channels[0].unit,'°C')
  await js("InkLab.receive({...configure,sources:['bluetooth']});chooseExperiment('蓝牙环境传感器')")
  assert.equal(await js("el('graphs').children.length"),3)
  assert.equal(await js("el('graphs').children[0].getAttribute('aria-pressed')"),'true')
  await js("el('graphs').children[1].click();tap('settings')")
  assert.equal(await js("el('panel').querySelectorAll('select').length"),0)
  assert.match(await js("el('panel').textContent"),/相对湿度.*1 Hz/)
  await js("tap('dismiss')")
  assert.equal(await js("sent.filter(e=>e.type==='start').length"),starts)
  for(const [w,h] of [[320,600],[360,740]]){
    await resize(w,h)
    assert(await js("el('graphs').scrollWidth<=el('graphs').clientWidth && el('hint').offsetHeight>0"))
  }
  await screenshot('phone-bluetooth-picker')
  await js("tap('run')")
  const start=await js("lastMessage('start')"),run=start.run
  assert.deepEqual(start,{type:'start',run,sources:['bluetooth'],rate:1,bleMetric:'humidity'})
  assert(await js("Array.from(el('graphs').children).every(b=>b.disabled)"))
  const row={type:'samples',source:'bluetooth',run,bleMetric:'humidity',rows:[[0,60]]}
  for(const invalid of [{run:run-1},{source:'humidity'},{bleMetric:undefined},{bleMetric:'temperature'},
    {rows:Array.from({length:513},(_,i)=>[i,30])},{rows:[[-1,2],[0,102],[0,-1],[0,null],[0,0,0]]}]){
    await receive({...row,...invalid})
  }
  await delay(200)
  assert.equal(await js("el('blank').hidden"),false)
  await receive({...row,rows:[[0,44.23],[1,49.12],[2,56.8],[4,52.29]]})
  await receive({type:'stopped',run:run-1,source:'bluetooth'})
  await delay(200)
  assert.match(await js("el('state').textContent"),/采集中/)
  await js("tap('share');el('panel').querySelector('button').click()")
  await delay(90)
  const shared=await js("lastMessage('share')")
  assert.deepEqual(shared.frame.channels,[{name:'RH',unit:'%',values:[44.23,49.12,56.8,52.29]}])
  assert.doesNotMatch(JSON.stringify(shared),/bleMetric|181a|2a6f|address|deviceId|paired/i)
  await receive({type:'stopped',run,source:'bluetooth'})
  assert.equal(await js("lastMessage('share').enabled"),false)
  await js("tap('run')")
  const resumed=await js("lastMessage('start').run")
  assert(resumed>run)
  await receive({...row,rows:[[9,99]]})
  await receive({...row,run:resumed,rows:[[-.5,99],[0,55.01]]})
  await delay(180)
  await js("InkLab.receive({...configure,sources:[]});tap('insert')")
  assert.deepEqual(await js("lastMessage('stop')"),{type:'stop',run:resumed})
  const saved=await js("lastMessage('insert').dataset")
  assert.deepEqual(saved.x,[0,1,2,4,5])
  assert.deepEqual(saved.channels[0].values,[44.23,49.12,56.8,52.29,55.01])
  await js("InkLab.receive({...configure,sources:['bluetooth']});el('graphs').children[2].click();tap('dismiss')")
  assert.match(await js("el('name').textContent"),/湿度/)
  await js("el('graphs').children[2].click();el('panel').querySelector('.primary').click()")
  assert.equal(await js("el('blank').hidden"),false)
  await resize(1216,780)
  await js("InkLab.receive({...configure,sources:['bluetooth'],dark:true});el('search').value='蓝牙';el('search').dispatchEvent(new Event('input'));tap('run')")
  const pressure=await js("lastMessage('start')")
  assert.equal(pressure.bleMetric,'pressure')
  await receive({...row,run:pressure.run,bleMetric:'pressure',rows:Array.from({length:45},(_,i)=>[i,1013.25+i*.04+Math.sin(i/4)*.25].map(n=>+n.toFixed(3)))})
  await delay(200)
  await screenshot('tablet-bluetooth-pressure')
  await js("window.dispatchEvent(new Event('pagehide'))")
  assert.deepEqual(await js("lastMessage('stop')"),{type:'stop',run:pressure.run})
  const before=await js("sent.filter(e=>e.type==='start').length")
  await receive({type:'file',name:'environment.phyphox',content:xml.replace('<analysis>','<analysis timedRun="true" timedRunStartDelay="4">')})
  assert.equal(await js("sent.filter(e=>e.type==='start').length"),before)
  await js("tap('run')")
  const custom=await js("lastMessage('start')")
  assert.deepEqual(custom,{type:'start',sources:['bluetooth'],run:custom.run,bleMetric:'temperature',rate:1})
  await receive({...row,run:custom.run,bleMetric:'temperature',rows:[[0,-9.82],[1,0],[2,22.5]]})
  await delay(180)
  await js("tap('insert')")
  assert.deepEqual(await js("lastMessage('insert').dataset.channels"),local.channels)
  await js("InkLab.receive(configure)")
  console.log('PASS paired BLE ESS · XML conversion, offline replay, explicit selection, resumed readings, stop, export boundary')
}
