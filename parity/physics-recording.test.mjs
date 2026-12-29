import assert from 'node:assert/strict'
import test from 'node:test'
import {readFileSync} from 'node:fs'
import S from '../harmony/entry/src/main/resources/rawfile/physics/signals.js'
import F from '../harmony/entry/src/main/resources/rawfile/physics/experiment.js'

const csv=text=>F.read(text,'measurement.csv').data
function apply(name,data) {
  const spec=S.lookup(name)
  const input=F.recording(spec,data)
  const model=new S.Engine(spec)
  for(let i=0;i<input.n;i+=1024){
    const end=Math.min(i+1024,input.n)
    assert.equal(input.feed(model,i,end),end-i)
  }
  return model
}

test('Recording replay normalizes only time offsets and declared physical units',()=>{
  const d=csv('Time [ms],Distance [cm]\n1200,70\n1325,80\n1450,83')
  const copy=structuredClone(d)
  const e=apply('depth',d)
  assert.deepEqual(e.view().x,[0,.125,.25])
  e.view().channels[0].values.forEach((v,i)=>assert(Math.abs(v-[.7,.8,.83][i])<1e-8))
  assert.deepEqual(d,copy)
  assert.deepEqual(apply('pressure',csv('t [s],p [Pa]\n0,99000\n1,100100')).view().channels[0].values,[990,1001])
  assert.deepEqual(apply('proximity',d).view().channels[0].values,[70,80,83])
})

test('Physical axes use their own units and order, never the derived norm',()=>{
  const sample=csv('Time [s],Z [µT],X [mT],Σ [uT],Y [T]\n0,0,0.003,100,0.000004\n.1,2,0,0,0')
  const result=apply('magnetic',sample).view()
  assert.deepEqual(result.channels.map(c=>c.values[0]),[3,4,0,5])
  const raw=F.readCsv(F.csv(result),'magnetic.csv')
  assert.deepEqual(apply('magnetic',raw).view().channels,result.channels)
  const spinner=apply('gyro',csv('t [s],x [deg/s],y [°/s],z [rad/s]\n0,90,180,1\n1,1,2,3')).view()
  assert(Math.abs(spinner.channels[0].values[0]-Math.PI/2)<1e-5)
  assert(Math.abs(spinner.channels[1].values[0]-Math.PI)<1e-5)
  assert.equal(spinner.channels[2].values[0],1)
})

test('Replay checks time and complete source schema before any input is applied',()=>{
  for(const invalid of ['t [s],d [m]\n0,1\n0,1','t [s],d [m]\n1,1\n0,1',
    't [s],d [m]\n1,0\n2,1','t [s],d [m]\n1,1\n2,-1','t,d [m]\n0,1\n1,2','t [m],d [s]\n0,3\n1,2',
    't [s],d [constructor]\n0,1\n1,1','t [s],d [m]\n0,1','t [s],d [m]\n0,1\n100000,1']){
    assert.throws(()=>F.recording(S.lookup('depth'),csv(invalid)),/invalid/)
  }
  for(const header of ['x [m/s²],y [m/s²]','x [g],x [g],z [g]','x [g],y [g],z [Pa]','x [g],y [g],z [g],Y [g]']){
    const row=header.split(',').map(()=>1).join(',')
    assert.throws(()=>F.recording(S.lookup('acceleration'),csv('t [s],'+header+'\n0,'+row+'\n1,'+row)),/invalid/)
  }
  for(const id of ['camera','elevator','location','tone','sonar'])assert.equal(F.recordingType(S.lookup(id)),null)
})

test('Bluetooth environment replay accepts only compatible columns and never requests hardware',()=>{
  const samples=[
    ['bluetooth','temperature','°C',[-9.82,0,22.5]],
    ['bluetoothHumidity','humidity','%',[0,44.23,100]],
    ['bluetoothPressure','pressure','hPa',[0,980.623,1013.25]]
  ]
  for(const [id,metric,unit,values] of samples){
    const sensor=S.lookup(id)
    assert.equal(sensor.bleMetric,metric)
    assert.equal(F.recordingType(sensor),metric)
    const engine=apply(id,csv('t [s],y ['+unit+']\n'+values.map((y,i)=>[i,y].join(',')).join('\n')))
    assert.deepEqual(engine.view().channels[0].values,values)
    assert.equal(engine.view().channels[0].unit,unit)
    assert.deepEqual([...engine.buffers.keys()],['bluetooth'])
    const reread=F.readCsv(F.csv(engine.view()),'environment.csv')
    assert.deepEqual(apply(id,reread).view().channels,engine.view().channels)
    assert.throws(()=>apply(id,csv('t [s],y [m]\n0,1\n1,2')),/invalid/)
  }
  const p=apply('bluetoothPressure',csv('t [ms],p [Pa]\n1000,101325\n2000,98062.3')).view()
  assert.deepEqual(p.x,[0,1])
  assert.deepEqual(p.channels[0].values.map(n=>Number(n.toFixed(3))),[1013.25,980.623])
  for(const [id,unit,v] of [['bluetooth','°C',-273.16],['bluetooth','°C',327.68],
    ['bluetoothHumidity','%',100.01],['bluetoothHumidity','%',-1],
    ['bluetoothPressure','hPa',-1],['bluetoothPressure','hPa',4294967.295]]){
    assert.throws(()=>apply(id,csv('t [s],y ['+unit+']\n0,1\n1,'+v)),/invalid/)
  }
})

test('Paired ESS readings retain physical units across the chart, board and share boundary',()=>{
  const vectors=JSON.parse(readFileSync(new URL('../shared/physics/ble-environment.json',import.meta.url),'utf8'))
  assert.equal(vectors.service,'181a')
  assert.deepEqual(vectors.metrics.map(m=>m.id),S.environment.map(s=>s.bleMetric))
  for(const {id,unit,samples} of vectors.metrics){
    const sensor=S.environment.find(s=>s.bleMetric===id)
    assert.equal(sensor.hints.rate,vectors.rate)
    const engine=new S.Engine(sensor,{filter:.1})
    assert.equal(engine.ingest(id,[[0,1]]),0)
    const rows=samples.map(({value},index)=>[index,value])
    const valid=samples.filter(({value})=>value!==null)
    assert.equal(engine.ingest('bluetooth',rows),valid.length)
    assert.equal(engine.ingest('bluetooth',[[0,0],[-1,0],[90,1,2],[90,'1'],[90,NaN]]),0)
    const view=engine.view()
    for(const wire of [S.frame(view,1,false),S.dataset(view,1)]){
      assert.equal(wire.channels.length,1)
      assert.equal(wire.channels[0].unit,unit)
      assert.deepEqual(wire.channels[0].values,valid.map(v=>v.value))
      assert(!Object.hasOwn(wire,'bleMetric'))
    }
  }
  assert.equal(S.validEnvironmentReading('constructor',0),false)
})

test('Offline audio rejects uneven sampling and never needs a microphone',()=>{
  const x=Array.from({length:4096},(_,i)=>i/16000)
  const d={x,xUnit:'s',channels:[{name:'A',values:x.map(v=>.6*Math.sin(2*Math.PI*500*v))}]}
  const curve=apply('spectrum',d).view()
  const y=curve.channels[0].values
  assert(Math.abs(curve.x[y.indexOf(Math.max(...y))]-500)<8)
  d.x[11]+=.4/16000
  assert.throws(()=>F.recording(S.lookup('spectrum'),d),/invalid/)
  d.x[11]=11/16000
  d.channels[0].values[24]=1.2
  assert.throws(()=>F.recording(S.lookup('spectrum'),d),/invalid/)
})
