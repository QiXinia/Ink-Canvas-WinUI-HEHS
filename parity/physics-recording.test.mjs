import assert from 'node:assert/strict'
import test from 'node:test'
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
  for(const id of ['camera','elevator','location','tone','sonar','bluetooth'])assert.equal(F.recordingType(S.lookup(id)),null)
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
