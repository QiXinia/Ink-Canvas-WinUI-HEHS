import test from 'node:test'
import assert from 'node:assert/strict'
import Experiments from '../harmony/entry/src/main/resources/rawfile/physics/format.js'

// Feed the same validated rows the native bridge supplies. XML defaults and the
// actual bridge message are exercised separately by check-physics-lab in Edge.
function session(...streams) {
  const buffers=new Map()
  const sensors=streams.map(({source='light',strategy='request',rate=10,stride=1,average=false},i)=>{
    const columns=[{component:'t',index:0,id:'t'+i},{component:'x',index:1,id:'x'+i}]
    if(source==='magnetic')columns.push({id:'a'+i,component:'accuracy',detail:true},{id:'m'+i,component:'abs',absolute:true})
    for(const c of columns)buffers.set(c.id,{size:4096,init:[],isStatic:false})
    return {source,strategy,rate,stride,average,columns}
  })
  const plan={sensors,buffers,controls:[],modules:[],sleep:0}
  const e=new Experiments.Engine({sources:[...new Set(sensors.map(d=>d.source))],plan})
  const values=(id='x0')=>e.columns.get(id).values.map(x=>Number(x.toFixed(8)))
  return {e,values,light:rows=>e.ingest('light',rows)}
}

test('requested and unlimited rates keep native sample times, without averaging',()=>{
  const s=session({average:true},{strategy:'generate',rate:0})
  assert.equal(s.light([[0,1],[.015,3],[.05,5],[.05,8],[.04,9],[.16,10]]),4)
  assert.deepEqual(s.values('t0'),[0,.015,.05,.16])
  assert.deepEqual(s.values('t1'),s.values('t0'))
  assert.deepEqual(s.values(),[1,3,5,10])
  assert.equal(s.e.dropped,2)
})

test('limit counts from the last emitted event and applies stride after averaging',()=>{
  const s=session({strategy:'limit',average:true},{strategy:'limit',stride:2})
  s.light([[0,0],[.08,8],[.16,16],[.24,24],[.32,32],[.40,40],[.48,48]])
  assert.deepEqual(s.values('t0'),[0,.16,.32,.48])
  assert.deepEqual(s.values(),[0,12,28,44])
  assert.deepEqual(s.values('t1'),[0,.32])
  assert.deepEqual(s.values('x1'),[0,32])
})

test('generated timestamps use past readings, carry through gaps and include an exact boundary once',()=>{
  const s=session({strategy:'generate'},{strategy:'generate',average:true})
  s.light([[.02,5],[.05,12],[.11,22],[.28,30],[.32,40],[.53,51]])
  assert.deepEqual(s.values('t0'),[.02,.12,.22,.32,.42,.52])
  assert.deepEqual(s.values(),[5,22,22,40,40,40])
  assert.deepEqual(s.values('x1'),[5,17,22,35,40,40])
})

test('auto uses received times at or below the 10% boundary and changes only the faster stream',()=>{
  const s=session({strategy:'auto'},{strategy:'auto',rate:50})
  s.light([[0,0],[1/11,1],[.19,2],[.29,3],[.39,4]])
  assert.deepEqual(s.values('t0'),[0,.09090909,.19,.29,.39])
  const a=session({strategy:'auto'},{strategy:'auto',rate:50})
  a.light(Array.from({length:21},(_,i)=>[i/50,i]))
  assert.deepEqual(a.values('t0'),[0,.1,.2,.3,.4])
  assert.deepEqual(a.values(),[0,5,10,15,20])
  assert.equal(a.values('t1').length,21)
})

test('pause clears pending averages and held measurements, long gaps are bounded',()=>{
  const s=session({strategy:'generate',average:true})
  s.e.resume(100,1700000000)
  s.light([[0,1],[.08,1000]])
  s.e.pause(100.08);s.e.resume(115,1700000015)
  s.light([[.12,3],[.22,7],[3600,8],[3600.1,12]])
  assert.deepEqual(s.values('t0'),[0,.12,.22,3600,3600.1])
  assert.deepEqual(s.values(),[1,3,7,8,12])
})

test('paired sensor details follow the held measurement and derived magnitude uses emitted values',()=>{
  const s=session({source:'magnetic',strategy:'generate',average:true})
  s.e.ingest('magnetic',[[0,3,4,0],[.04,6,0,0],[.06,0,8,0],[.23,0,0,12],[.3,0,0,2]],
    [{accuracy:0},{accuracy:3},{accuracy:1},{accuracy:2},{accuracy:3}])
  assert.deepEqual(s.values('t0'),[0,.1,.2,.3])
  assert.deepEqual(s.values('a0'),[0,1,1,3])
  assert.deepEqual(s.values('m0'),[5,5,8,7])
})

test('large hardware timestamp jumps do not expand unrelated audio or Bluetooth inputs',()=>{
  const s=session({source:'audio',strategy:'generate',rate:48000})
  s.e.rate=48000
  s.e.ingest('audio',[[0,.1],[12,.2]])
  assert.deepEqual(s.values('t0'),[0,12])
  const b=session({source:'bluetooth',strategy:'generate',rate:1})
  b.e.spec.bleMetric='temperature'
  b.e.ingest('bluetooth',[[0,16],[9,21]])
  assert.deepEqual(b.values(),[16,21])
})
