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
  for(const id of ['camera','location','tone','sonar'])assert.equal(F.recordingType(S.lookup(id)),null)
})

test('One timestamp column feeds both motion sensors with axis and unit checks',()=>{
  const path=new URL('../shared/physics/examples/rotation.csv',import.meta.url)
  const raw=csv(readFileSync(path,'utf8')),copy=structuredClone(raw)
  const e=apply('centrifugal',raw),d=e.view()
  assert.deepEqual(raw,copy)
  assert.deepEqual(d.x,[0,.1,.2,.3,.4])
  assert.deepEqual(d.channels.map(c=>c.unit),['rad/s','m/s²','m'])
  assert.deepEqual(d.channels[0].values,[2,2,4,4,2])
  assert.deepEqual(d.channels[1].values,[1,1,4,4,1])
  assert.deepEqual(d.channels[2].values,[.25,.25,.25,.25,.25])
  assert.deepEqual(F.recordingSources(S.lookup('centrifugal')),['gyro','linear'])
  const replay=F.recording(S.lookup('centrifugal'),raw)
  const chunked=new S.Engine(S.lookup('centrifugal'))
  assert.equal(replay.feed(chunked,0,2),2)
  assert.equal(replay.feed(chunked,2,5),3)
  assert.deepEqual(chunked.view(),d)
  assert.throws(()=>replay.feed({ingest:(id,rows)=>id==='linear'?0:rows.length},0,2),/invalid/)
})

test('Pressure and gravity-bearing acceleration use the same time origin in an elevator',()=>{
  const raw=csv('Time [ms],acceleration Z [g],pressure [Pa],Acceleration X [m/s²],acceleration Y [g]\n120,1,101325,0,0\n320,1.1,101320,0,0\n520,1,101315,0,0')
  const model=apply('elevator',raw), d=model.view()
  assert.deepEqual(d.x,[0,.2,.4])
  assert.equal(d.channels[0].values[0],0)
  assert(d.channels[0].values[1]>0)
  assert(d.channels[1].values[2]>0)
  assert(Math.abs(d.channels[2].values[1]-.980665)<1e-8)
  assert.deepEqual(d.channels.map(c=>c.unit),['m','m/s','m/s²'])
  for(const change of [
    r=>{r.channels[1].values[2]=0},r=>{r.channels[0].name='linear Z'},r=>{r.channels[0].name='Z'},
    r=>{r.channels[1].name='pressure X'},r=>{r.channels[1].unit='m'},r=>{r.channels[0].name='acceleration Y'},
    r=>{r.channels.pop()},r=>{r.channels.push(r.channels[1])},r=>{r.x[2]=r.x[1]}
  ]){
    const modified=structuredClone(raw);change(modified)
    assert.throws(()=>F.recording(S.lookup('elevator'),modified),/invalid/)
  }
})

test('Mixed recordings require unambiguous names and a supported full set of physical columns',()=>{
  const spec={sources:['acceleration','gravity']}
  const csvText='t [s],acceleration X [m/s²],acceleration Y [m/s²],gravity X [g],gravity Y [g],gravity Z [g],acceleration Z [g]\n0,1,0,0,0,1,0\n1,0,2,0,0,1,0'
  const received={}
  const replay=F.recording(spec,csv(csvText))
  replay.feed({ingest:(id,rows)=>{received[id]=rows;return rows.length}},0,2)
  assert.deepEqual(received,{acceleration:[[0,1,0,0],[1,0,2,0]],gravity:[[0,0,0,9.80665],[1,0,0,9.80665]]})
  for(const bad of [['light','light'],['gravity','linear','pressure'],['audio','gyro'],['bluetooth','pressure'],
    ['spectroscopy','light'],['pressure','location'],['camera','linear'],['depth','light']]){
    assert.equal(F.recordingType({sources:bad}),null)
  }
  assert.throws(()=>F.recording(spec,csv(csvText.replace('acceleration X','gravity X'))),/invalid/)
  assert.throws(()=>F.recording(spec,csv(csvText.replace('gravity Z','other Z'))),/invalid/)
  assert.equal(F.recordingType({...spec,plan:{sensors:[{columns:[{detail:true}]}]}}),null)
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
