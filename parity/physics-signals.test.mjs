import assert from 'node:assert/strict'
import test from 'node:test'
import S from '../harmony/entry/src/main/resources/rawfile/physics/signals.js'
import Files from '../harmony/entry/src/main/resources/rawfile/physics/experiment.js'

const close=(value,want,d=1e-6)=>assert.ok(Math.abs(value-want)<d,'Expected '+want+' ± '+d+', got '+value)
const sample=(n,f)=>Array.from({length:n},(_,i)=>f(i))
const wave=(frequency,rate,n)=>sample(n,i=>.5*Math.sin(2*Math.PI*frequency*i/rate))

test('Every built-in experiment produces a valid visible frame from deterministic offline input',()=>{
  assert.equal(new Set(S.specs.map(s=>s.id)).size,S.specs.length)
  assert.ok(S.specs.length>=40)
  for (const spec of S.specs) {
    const engine=new S.Engine(spec)
    for (const source of spec.sources) {
      if (source==='audio') {
        const samples=spec.id==='sonar'?S.chirp(48000,.012,1200,5200):wave(750,48000,512)
        for(let i=0;i<5;i++)engine.audio(i*.1,48000,samples)
        continue
      }
      const rows=sample(400,i=>source==='camera'?
        [i/10,i/400,i/400,i/400,i/400,0,0,i/400]:[i/50,...sample(S.fields[source]||1,k=>
        source==='pressure'?1013-.005*i:source==='steps'?i:2+Math.sin(i*.21+k))])
      assert.equal(engine.ingest(source,rows),rows.length,spec.id)
    }
    const data=engine.view()
    assert.ok(S.valid(data),spec.id)
    const frame=S.frame(data,1)
    assert.ok(S.valid(frame,256),spec.id)
    assert.equal(frame.running,false)
    assert.equal(frame.channels.length,data.channels.length)
    assert.ok(Buffer.byteLength(JSON.stringify(frame))<=65536,spec.id)
  }
})

test('Camera readings require one complete normalized measurement and preserve hue around zero',()=>{
  const e=new S.Engine('camera',{filter:.1})
  assert.equal(e.ingest('camera',[[0,.5],[0,2,1,1,1,0,0,1],[0,1,1,1,1,360,0,1],
    [1,.2126,1,0,0,359.5,1,1],[2,.7152,0,1,0,.5,1,1],[3,.2126,1,0,0,0,1,-1]]),2)
  assert.equal(e.dropped,4)
  assert.deepEqual(e.buffers.get('camera').tail().map(row=>row[5]),[359.5,.5])
  assert.deepEqual(e.view().channels[0].values,[.2126,.7152])
})

test('Fixed buffers wrap in chronological order and reject wrong dimensions, reversed timestamps and invalid values',()=>{
  const ring=new S.Ring(3)
  for(let i=0;i<10;i++)ring.push(i)
  assert.equal(ring.total,10)
  assert.equal(ring.at(-1),9)
  assert.deepEqual(ring.tail(),[7,8,9])
  const m=new S.Engine('acceleration')
  assert.equal(m.ingest('gyro',[[0,3,4,0]]),0)
  assert.equal(m.ingest('acceleration',[[1,3,4,0],[1,3,4,0],[0,1,1,1],[2,4,5],[2,NaN,0,0],[3,1e13,0,0]]),1)
  assert.equal(m.view().dropped,5)
  assert.deepEqual(m.view().channels.map(c=>c.values[0]),[3,4,0,5])
  const a=new S.Engine('altimeter')
  assert.equal(a.ingest('pressure',[[0,-1],[1,0],[2,1013.25]]),1)
  close(a.view().channels[0].values[0],0)
})

test('Known samples recover spectral peak, normalized autocorrelation and pulse echo distance',()=>{
  const sr=48000, audio=wave(750,sr,4096)
  const spectrum=S.spectrum(audio,sr,4096)
  close(spectrum.frequency,750,.05)
  close(spectrum.y[64],.5,.0001)
  const correlation=S.correlation(audio,sr,4096)
  close(correlation.frequency,750,1)
  close(correlation.y[0],1)
  const pulse=S.chirp(sr,.012,1200,5200)
  const signal=Array(4096).fill(0)
  pulse.forEach((v,i)=>{signal[125+i]=v*.5;signal[1085+i]=v*.14})
  close(S.echo(signal,sr,343).distance,3.43,.02)
  assert.equal(S.echo(Array(4096).fill(0),sr,343).distance,0)
  assert.equal(new S.Engine('scope').audio(0,48000,[1.5]),0)
})

test('Motion models use real time, the selected axis and aligned secondary readings',()=>{
  const spring=new S.Engine('spring',{mass:.25,axis:0})
  spring.ingest('acceleration',sample(1200,i=>[i/100,Math.sin(i/100*2*Math.PI),0,9.80665]))
  const result=new Map(spring.view().metrics.map(([key,value])=>[key,value]))
  close(result.get('T'),1)
  close(result.get('k'),Math.PI**2)
  const roll=new S.Engine('roll',{radius:.2,axis:0})
  roll.ingest('gyro',[[0,1,0,0],[.2,3,0,0],[.8,3,0,0]])
  const values=roll.view().channels.map(c=>c.values.at(-1))
  close(values[0],2.2)
  close(values[1],.44)
  close(values[2],.6)
  const force=new S.Engine('centrifugal')
  force.ingest('gyro',[[2,4,0,0],[3,4,0,0]])
  assert.equal(force.view().x.length,0)
  force.ingest('linear',[[2.1,8,0,0]])
  assert.deepEqual(force.view().x,[2])
  close(force.view().channels[2].values[0],.5)
})

test('Statistics respect nonuniform times and separate channels by physical unit',()=>{
  const stats=S.stats([2,4,10],[0,1,4])
  close(stats.slope,2)
  close(stats.area,24)
  close(stats.intercept,2)
  close(stats.rms,Math.sqrt(40))
  const channels=[
    {unit:'m',values:[0,1]},{unit:'hPa',values:[999,1000]},{unit:'m',values:[-2,0]},
    {unit:'°C',values:[18,18]}]
  const axes=S.scales(channels,20,400)
  assert.deepEqual(axes.map(a=>a.indices),[[0,2],[1],[3]])
  for(const [i,axis] of axes.entries()){
    assert.ok(axis.min<axis.max)
    assert.ok(axis.top<axis.bottom)
    if(i>0)assert.ok(axis.top>axes[i-1].bottom)
    close(axis.y(axis.min),axis.bottom)
    close(axis.y(axis.max),axis.top)
  }
  assert.equal(S.nearest([10,1,7,4],6.8),2)
})

test('Visible extrema survive reduction, while local and projected data remain separate',()=>{
  const x=sample(65536,i=>i/1000)
  const channels=sample(6,k=>({name:'C'+k,unit:'m',values:x.map((_,i)=>i===777+k?75:i===52001+k?-75:0)}))
  const d={title:'lab',xName:'time',xUnit:'s',x,channels}
  const full=S.dataset(d,7),wire=S.frame(d,7,true)
  assert.equal(full.x.length,65536)
  assert(wire.x.length<=256)
  assert.equal(wire.x[0],0)
  assert.equal(wire.x.at(-1),65.535)
  assert(wire.x.every((v,i)=>!i||v>wire.x[i-1]))
  assert(wire.running&&!full.running)
  for(const c of wire.channels){assert(c.values.includes(75));assert(c.values.includes(-75))}
  assert.throws(()=>S.frame(d,0))
  assert.throws(()=>S.dataset({...d,x:[1]},1))
})

test('Readable axis labels preserve exact zero and adjacent samples at extreme scales',()=>{
  for(const [min,max,n] of [[-1.18,1.18,2],[-.99999995,1.00000035,6],[0,24.875,3],[-2e-8,3.1e-8,4],
    [0,1e-317,4],[1e11,1e11+.001,7],[999.8,1001.25,4],[-50,-20,5],[.49999,.50001,1]]){
    const ticks=S.ticks(min,max,n)
    assert.ok(ticks.length>=2&&ticks.length<=25)
    assert.equal(new Set(ticks.map(t=>t.label)).size,ticks.length)
    for(const [i,{value,label}] of ticks.entries()){
      assert.ok(value>=min&&value<=max)
      if(i)assert.ok(value>ticks[i-1].value)
      assert.equal(Number(label),value)
    }
    if(min<0&&max>0)assert.ok(ticks.some(t=>t.value===0&&t.label==='0'))
  }
  assert.deepEqual(S.ticks(-1.18,1.18,2).map(t=>t.label),['-1','0','1'])
  assert.deepEqual(S.ticks(0,24.875,3).map(t=>t.label),['0','10','20'])
  assert.deepEqual(S.ticks(1,1),[])
  assert.deepEqual(S.ticks(1,Infinity),[])
})

test('CSV and JSON round trips retain names, units and all numeric data',()=>{
  const data={title:'test',xName:'Time',xUnit:'s',x:[0,.125,2],channels:[
    {name:'A',unit:'m',values:[-1,1,0]},{name:'B',unit:'Hz',values:[12,14,10]}]}
  for(const ext of ['csv','json']){
    const output=Files.write(data,ext)
    const imported=Files.read(output.content,output.name).data
    assert.deepEqual(imported.channels,data.channels)
    assert.deepEqual(imported.x,data.x)
  }
  assert.throws(()=>Files.read('x,y\n0,NaN\n1,Infinity','wrong.csv'))
  assert.throws(()=>Files.read('{"x":[0],"channels":[{"values":[]}]}','wrong.json'))
})
