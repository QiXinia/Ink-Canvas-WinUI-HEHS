// Test XML parsing, sensor start requests and exported data in the real lab WebView assets.
import assert from 'node:assert/strict'
import { setTimeout as delay } from 'node:timers/promises'

const dual=`<phyphox version="1.21"><title>双传感器采样</title>
  <data-containers>
    <container size="64">ax</container><container size="64">at</container>
    <container size="64">gx</container><container size="64">gt</container>
  </data-containers>
  <input>
    <sensor type="accelerometer" rate="10" rateStrategy="generate">
      <output component="t">at</output><output component="x">ax</output>
    </sensor>
    <sensor type="gyroscope" rate="20" rateStrategy="request">
      <output component="t">gt</output><output component="x">gx</output>
    </sensor>
  </input>
  <views><view label="实测采样">
    <graph label="加速度" labelX="时间" labelY="X" unitX="s" unitY="m/s²">
      <input axis="x">at</input><input axis="y">ax</input>
    </graph>
    <graph label="角速度" labelX="时间" labelY="X" unitX="s" unitY="rad/s">
      <input axis="x">gt</input><input axis="y">gx</input>
    </graph>
  </view></views>
</phyphox>`

export async function checkLabSampling(js) {
  const read=(version,strategy='',rate=20)=>{
    const xml='<phyphox'+(version?' version="'+version+'"':'')+'><input><sensor type="accelerometer" rate="'+rate+'"'+
      (strategy?' rateStrategy="'+strategy+'"':'')+'><output component="t">t</output><output component="x">x</output></sensor></input></phyphox>'
    return js('(()=>{const s=InkExperiments.parse('+JSON.stringify(xml)+').spec;return [s.plan.sensors[0].strategy,s.hints.rate]})()')
  }
  assert.deepEqual(await read(''),['limit',200])
  assert.deepEqual(await read('1.9'),['limit',200])
  assert.deepEqual(await read('1.13'),['limit',200])
  assert.deepEqual(await read('1.14'),['auto',20])
  assert.deepEqual(await read('1.21','request',12.25),['request',13])
  assert.deepEqual(await read('1.21','generate'),['generate',200])
  assert.deepEqual(await read('1.21','auto',0),['auto',200])
  await assert.rejects(read('1.21','bad'),/unsupported/)
  await assert.rejects(read('1.21','generate',201),/invalid|unsupported/)
  const send=e=>js('InkLab.receive('+JSON.stringify(e)+')')
  await js("InkLab.receive({...configure,sources:['acceleration','gyro'],locale:'zh-Hans',dark:false});tap('dismiss')")
  const count=await js("sent.filter(e=>e.type==='start').length")
  await send({type:'file',name:'two-rates.phyphox',content:dual})
  assert.equal(await js("sent.filter(e=>e.type==='start').length"),count)
  await js("tap('run')")
  const start=await js("lastMessage('start')")
  assert.deepEqual(start.sources,['acceleration','gyro'])
  assert.deepEqual(start.sourceRates,[200,20])
  assert.equal(start.rate,200)
  const run=start.run
  await send({type:'samples',run,source:'acceleration',rows:[[0,1,0,0],[.05,2,0,0],[.21,10,0,0],[.3,15,0,0]]})
  await send({type:'samples',run,source:'gyro',rows:[[0,3,0,0],[.06,4,0,0],[.18,9,0,0]]})
  await delay(220)
  await js("tap('run');tap('insert')")
  const fixed=await js("lastMessage('insert').dataset")
  assert.deepEqual(fixed.x.map(n=>Number(n.toFixed(7))),[0,.1,.2,.3])
  assert.deepEqual(fixed.channels[0].values,[1,2,2,15])
  await js("el('graphs').children[1].click();tap('insert')")
  const raw=await js("lastMessage('insert').dataset")
  assert.deepEqual(raw.x,[0,.06,.18])
  assert.deepEqual(raw.channels[0].values,[3,4,9])
  await js('InkLab.receive(configure)')
  console.log('PASS versioned sampling, independent source rates, exact time grid and raw timestamps')
}
