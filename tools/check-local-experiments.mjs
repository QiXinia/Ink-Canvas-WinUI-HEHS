// Optional interoperability run. The upstream experiments are local test inputs
// supplied by the developer and are never packaged with Ink Canvas.
import assert from 'node:assert/strict'
import { lstatSync, readFileSync, readdirSync } from 'node:fs'
import { join } from 'node:path'

function localInputs(path) {
  const info = lstatSync(path)
  const filenames = /^[A-Za-z0-9._-]+\.phyphox$/
  let remaining = 24*1024*1024
  if (info.isFile() && info.size <= remaining && path.endsWith('.json')) {
    const files = JSON.parse(readFileSync(path,'utf8'))
    assert(files && typeof files==='object' && !Array.isArray(files))
    const entries = Object.entries(files)
    assert(entries.every(([name,data])=>filenames.test(name) && typeof data==='string' && Buffer.byteLength(data)<=4194304))
    return entries
  }
  assert(info.isDirectory(),'Supply a directory of local .phyphox files')
  const entries = []
  for (const name of readdirSync(path).filter(n=>filenames.test(n)).sort()) {
    const file = join(path,name), stat = lstatSync(file)
    assert(stat.isFile() && stat.size<=4194304 && (remaining-=stat.size)>=0,'Invalid or oversized local fixture')
    entries.push([name,readFileSync(file,'utf8')])
  }
  return entries
}

// This function runs inside the local browser. It passes XML only to the
// restricted numeric interpreter. It never posts start, tone or share events.
function evaluateExperiment(xml,id) {
  let phase='parse'
  try {
    const {spec}=InkExperiments.parse(xml)
    if (!spec?.plan) return {phase:'preset'}
    phase='analysis'
    const model=new InkExperiments.Engine(spec,{...InkSignals.defaults,...spec.hints},false)
    const audio=spec.sources.includes('audio'), rate=spec.hints.rate||100
    const step=audio?2048:20, total=audio?98304:2400
    const decode=v=>v<=.04045?v/12.92:((v+.055)/1.055)**2.4
    function patch(i,t){
      if(id==='camera-hsv')return [t,.4288,.25,.5,.25,120,.5,.5]
      if(id==='camera_stopwatch_hue'){
        const h=((i+15)%30)*12
        const rgb=[5,3,1].map(offset=>{
          const k=(offset+h/60)%6
          return .85-.51*Math.max(0,Math.min(k,4-k,1))
        })
        const luma=.2126*rgb[0]+.7152*rgb[1]+.0722*rgb[2]
        return [t,luma,...rgb,h,.6,.85]
      }
      const value=.5+.35*Math.sin(2*Math.PI*.625*t)
      return [t,value,value,value,value,0,0,value]
    }
    const impacts=new Set([.18,.54,.86,1.14,1.38,1.58].map(t=>Math.round(t*rate)))
    function synthetic(source,t,channel) {
      // Use ideal input clocks. The expected measurements below are derived
      // independently from the chosen motion, event times and echo delay.
      const sample=Math.round(t*rate)
      if(id==='centripetal_acceleration')return channel===0?(source==='linear'?8:4):0
      if(id==='inclination')return [3,4,12][channel]
      if(id==='roll')return channel===1?-3:0
      if(id==='elevator')return source==='pressure'?1013.25*(1-.5*t/44330.769230769)**(1/.190294957):0
      if(id==='magnetic_ruler')return channel===0 && sample%rate===Math.floor(rate/2)?30:0
      if(id==='motion_stopwatch')return channel===0 && sample%(rate/2)===Math.round(rate*.25)?2:0
      if(id==='optical_stopwatch'||id==='proximity_stopwatch'){
        if(t%.5>=.125 && t%.5<.25)return 0
        return source==='light'?400:9
      }
      if(id==='inelastic_collision')return impacts.has(sample) ? .5 : 0
      if(id==='applause_multi')return sample%2 ? .125 : -.125
      if(id==='sonar') {
        // Synthetic 10 ms sweep followed by a weaker echo, entirely in memory.
        function pulse(i){
          if(i<0||i>=480)return 0
          const t=i/rate
          return Math.sin(Math.PI*i/479)**2 * Math.sin(2*Math.PI*t*(2000+400000*t))
        }
        const i=sample%2048
        return .6*pulse(i)+.18*pulse(i-480)
      }
      const motion=Math.sin(4*Math.PI*t)
      // The stopwatch uses zero as an unset timestamp. Wait 125 ms before
      // the first pulse. Doppler measures near its configured 1000 Hz carrier.
      if(source==='audio' && id==='acoustic_stopwatch')return t%.25>=.125 && t%.25<.129 ? .25 : 0
      if(source==='audio' && id==='doppler')return .3*Math.sin(2*Math.PI*t*1020)
      if(source==='location')return [31,114,185,5,3][channel]
      if(source==='magnetic'&&id==='magnetometer')return [3,4,0][channel]
      if(id==='mag_spectrum'||id==='acc_spectrum')return Math.sin(2*Math.PI*6.25*t)
      if(source==='depth')return 1+.25*motion
      if(source==='light')return 450+50*motion
      if(source==='pressure')return 1000+3*motion
      if(source==='proximity')return motion>0?9:0
      if(['acceleration','linear','gyro'].includes(source)){
        const gravity=source==='acceleration'&&channel===2?9.80665:0
        return gravity+motion*(channel===1 ? .25 : 1)
      }
      return .3*Math.sin(2*Math.PI*t*(source==='audio'?440:2+channel))
    }
    if(spec.sources.includes('spectroscopy')){
      const positions=Array.from({length:61},(_,i)=>200+2*i)
      const line=positions.map(x=>.12+.68*Math.exp(-.5*((x-240)/5)**2))
      assertSpectrum(model.spectrum({t:.1,positions,redLinear:line,greenLinear:line,blueLinear:line,
        aperture:1,iso:100,shutterSpeed:1/60}))
      model.calibrate([200,420,320,660])
      function assertSpectrum(valid){if(!valid)throw Error('invalid')}
    }
    for(let start=0;start<total&&!spec.sources.includes('spectroscopy');start+=step){
      for (const source of spec.sources) {
        const count=InkSignals.fields[source]||1
        const rows=Array.from({length:step},(_,k)=>{
          const t=(start+k)/rate
          if(source==='camera')return patch(start+k,t)
          return [t,...Array.from({length:count},(_,i)=>synthetic(source,t,i))]
        })
        if (audio) model.audio(rows[0][0],rate,rows.map(r=>r[1]))
        else if(source==='camera')model.ingest(source,rows,rows.map(r=>({
          iso:100,aperture:1,shutterSpeed:1/60,
          redLinearMean:decode(r[2]),greenLinearMean:decode(r[3]),blueLinearMean:decode(r[4])
        })))
        else if(source==='location')model.ingest(source,rows,
          rows.map(()=>({z:156,zwgs84:185,dir:270,zAccuracy:1.5,status:1,satellites:9})))
        else if(source==='magnetic')model.ingest(source,rows,rows.map(()=>({accuracy:3})))
        else model.ingest(source,rows)
      }
      if(!audio||(start+step)%8192===0)model.view()
    }
    phase='view'
    const graphs=spec.plan.graphs.map((_,i)=>{
      model.select(i)
      const {x,channels,metrics,heatmap}=model.view()
      const values=channels[0].values
      const complete=channels.every(c=>c.values.length===x.length && c.values.every(Number.isFinite))
      if(!complete||!x.every(Number.isFinite))throw Error('invalid')
      const peak=values.reduce((best,v,i)=>v>values[best]?i:best,0)
      return {count:x.length,unit:channels[0].unit,peak:x[peak],rows:heatmap?.rows.length,
        mean:values.length?values.reduce((a,b)=>a+b,0)/values.length:null,
        min:values.reduce((a,b)=>Math.min(a,b),Infinity),max:values.reduce((a,b)=>Math.max(a,b),-Infinity),
        readings:metrics.map(([,value,unit])=>[Number(value),unit]).filter(([n])=>Number.isFinite(n))}
    })
    // Output declarations are visual previews. Do not count these as
    // active experiments or read a microphone as a side effect of import.
    const mode=spec.sources.includes('spectroscopy')?'spectral-data':spec.plan.preview?'preview':spec.sources.includes('depth')?'depth-data':'samples'
    return {phase:graphs.some(g=>g.count>0)?mode:'empty',graphs}
  } catch (e) {
    const failure=['invalid','unsupported','budget'].includes(e.message)?e.message:'unexpected'
    return {phase,failure}
  }
}

export async function checkLocalExperiments(js,path) {
  const files=localInputs(path)
  assert(files.length>0 && files.length<=128,'Use at most 128 local experiments')
  const results=new Map(), reasons=new Map()
  const before=await js("sent.length")
  for(const [name,xml] of files) {
    const id=name.slice(0,-8)
    const result=await js('('+evaluateExperiment.toString()+')('+JSON.stringify(xml)+','+JSON.stringify(id)+')')
    results.set(id,result)
    const status=result.failure||result.phase
    reasons.set(status,(reasons.get(status)||0)+1)
    assert.notEqual(result.failure,'unexpected',name+' failed during '+result.phase)
  }
  assert.equal(await js("sent.length"),before,'File probes must not send native messages')
  console.log('Local definition results',Object.fromEntries(reasons))
  let checked=0
  function check(name,verify,phase='samples') {
    if(!results.has(name))return
    const r=results.get(name)
    assert.equal(r.phase,phase,name+' produced no finite output')
    verify(...r.graphs)
    checked++
  }
  function reading(g,unit,target,error){
    const v=g.readings.find(pair=>pair[1]===unit)?.[0]
    assert(Math.abs(v-target)<=error,'Expected '+target+' '+unit+', got '+v)
  }
  function constant(g,unit,value,tolerance=1e-6) {
    assert.equal(g.unit,unit)
    assert(g.count>0 && Math.abs(g.min-value)<=tolerance && Math.abs(g.max-value)<=tolerance,
      'Expected '+value+' '+unit+', got '+g.min+'…'+g.max)
  }
  check('centripetal_acceleration',(a,quadratic,history,omega)=>{
    for(const graph of [a,quadratic,history])constant(graph,'m/s²',8)
    constant(omega,'rad/s',4)
    assert.equal(a.peak,4)
    assert.equal(quadratic.peak,16)
  })
  check('roll',(speed,converted,angular)=>{
    constant(angular,'rad/s',-3)
    constant(speed,'m/s',-3*.05)
    constant(converted,'km/h',-3*.05*3.6)
  })
  check('inclination',(...angles)=>{
    const axes=[[4,12],[3,12],[12,4],[3,4],[4,3],[12,3],[5,12],[3,4]]
    assert.equal(angles.length,axes.length)
    axes.forEach(([y,x],i)=>constant(angles[i],'°',Math.atan2(y,x)*180/Math.PI))
  })
  check('elevator',(height,speed,acceleration,pressure)=>{
    assert.equal(height.unit,'m')
    assert.equal(speed.unit,'m/s')
    assert.equal(pressure.unit,'hPa')
    constant(acceleration,'m/s²',0)
    // The first sample precedes averaging. Judge the slope over the
    // constant-speed interval after the first completed barometer window.
    assert(Math.abs(height.min)<1e-6 && Math.abs(pressure.max-1013.25)<1e-6)
    assert(Math.abs(speed.mean-.5)<.005 && Math.abs(speed.max-.5)<.001)
    assert(Math.abs(height.max-47.5)<.3)
  })
  check('magnetic_ruler',(distance,speed,field)=>{
    assert.equal(distance.unit,'m')
    assert.equal(distance.count,96)
    assert.equal(distance.min,0)
    assert.equal(distance.max,9.5)
    assert.equal(field.unit,'µT')
    assert.equal(field.max,30)
    constant(speed,'m/s',.1)
  })
  check('motion_stopwatch',(period,_,total,times)=>{
    constant(period,'s',.5)
    reading(times,'Hz',2,1e-6)
    reading(times,'1/min',120,1e-6)
    assert.deepEqual(total.readings.map(([time])=>time),[.5,1,1.5,2,2.5])
  })
  for(const [name,unit,bright] of [['optical_stopwatch','lx',400],['proximity_stopwatch','cm',9]]) {
    check(name,(signal,spacing,total,width)=>{
      assert.equal(signal.unit,unit)
      assert.equal(signal.max,bright)
      assert.equal(signal.min,0)
      constant(spacing,'s',.5)
      constant(width,'s',.125)
      assert.deepEqual(total.readings.map(([time])=>time),[.5,1,1.5,2,2.5])
    })
  }
  check('applause_multi',score=>constant(score,'',Math.sqrt(9600)*.125/.5))
  check('inelastic_collision',(height,energy)=>{
    const intervals=[.36,.32,.28,.24,.2]
    assert.deepEqual(height.readings.filter(([,unit])=>unit==='s').map(([t])=>t),intervals)
    const heights=height.readings.filter(([,unit])=>unit==='cm').slice(1)
    assert.equal(heights.length,intervals.length)
    intervals.forEach((t,i)=>assert(Math.abs(heights[i][0]-100*9.81*t*t/8)<.0051))
    assert(Math.abs(energy.readings[1][0]-100*(.32/.36)**2)<.051)
  })
  check('sonar',(history,distance,weighted,_,__,delay)=>{
    assert.equal(distance.count,1440)
    assert(Math.abs(delay.peak-.01)<1/48000)
    assert(Math.abs(distance.peak-170)<.01 && history.peak===distance.peak)
    assert(Math.abs(distance.max-.3)<1e-5)
    assert(Math.abs(weighted.max-.3*1.7)<1e-5)
  },'preview')
  for(const name of ['pendulum','spring']) check(name,g=>{
    reading(g,'s',.5,.005)
    reading(g,'Hz',2,.02)
  })
  check('gps',(lat,lon,alt,speed,dir,track,dial)=>{
    for(const [graph,unit,value] of [[lat,'°',31],[lon,'°',114],[alt,'m',156],[speed,'m/s',5],[dir,'°',270],[dial,'km/h',18]]){
      assert.equal(graph.unit,unit)
      assert.equal(graph.min,value)
      assert.equal(graph.max,value)
    }
    reading(dial,'km/h',18,.01)
    assert.equal(track.unit,'km')
  })
  check('magnetometer',(x,y,z,total)=>{
    for(const [g,value] of [[x,3],[y,4],[z,0],[total,5]]){
      assert.equal(g.unit,'µT')
      assert.equal(g.min,value)
      assert.equal(g.max,value)
    }
  })
  for(const name of ['acc_spectrum','mag_spectrum'])check(name,(spectrum,history)=>{
    reading(spectrum,'Hz',6.25,.01)
    assert.equal(spectrum.peak,6.25)
    assert.equal(history.peak,6.25)
    assert.equal(history.count,256)
    assert(history.rows>1)
    assert.equal(spectrum.max,history.max)
  })
  check('frequency_history',(frequency,period)=>{
    assert.equal(frequency.unit,'Hz')
    assert.equal(period.unit,'s')
    assert(Math.abs(frequency.mean-440)<1)
    assert(Math.abs(period.mean-1/440)<.00001)
  })
  check('camera-hsv',(hue,saturation)=>{
    assert.equal(hue.unit,'°')
    assert.deepEqual([hue.min,hue.max,saturation.mean],[120,120,.5])
  })
  check('camera-luminance',(luminance,luma)=>{
    for(const [key,gamma] of [['min',.15],['max',.85]]){
      assert(Math.abs(luma[key]-gamma)<1e-6)
      assert(Math.abs(luminance[key]-((gamma+.055)/1.055)**2.4)<1e-6)
    }
  })
  check('camera_spectrum_luma',(spectrum,history)=>{
    reading(spectrum,'Hz',.625,.001)
    assert.equal(spectrum.peak,.625)
    assert.equal(history.peak,.625)
    assert(history.rows>1)
  })
  for(const [name,dt] of [['camera_stopwatch_hue',3],['camera_stopwatch_luma',.8]]){
    check(name,(signal,fps,trigger)=>{
      // Two luma excursions per period; hue crosses the red range once.
      assert.equal(fps.unit,'Hz')
      assert(Math.abs(fps.mean-10)<.01)
      assert.equal(trigger.unit,'s')
      assert(Math.abs(trigger.mean-dt)<.11,name+' interval '+trigger.mean+' s')
    })
  }
  check('spectroscopy',(raw,calibrated)=>{
    assert.equal(raw.unit,'a.u.')
    assert.equal(raw.peak,240)
    assert(Math.abs(raw.max-.8)<1e-6)
    assert.equal(calibrated.peak,500)
    assert.equal(calibrated.count,61)
  },'spectral-data')
  check('depth',g=>{
    assert.equal(g.unit,'m')
    assert(Math.abs(g.min-.75)<.002 && Math.abs(g.max-1.25)<.002)
  },'depth-data')
  check('audio_spectrum',g=>{
    reading(g,'Hz',440,12)
    assert(Math.abs(g.peak-440)<12)
  },'preview')
  check('strobe',g=>{
    assert.equal(g.min,0)
    assert.equal(g.max,1)
    assert.deepEqual(g.readings,[[200,'ms'],[100,'ms'],[100,'ms']])
  },'preview')
  check('tone_generator',g=>{
    assert(Math.abs(g.min+.5)<.001 && Math.abs(g.max-.5)<.001)
  },'preview')
  check('audio_autocorrelation',g=>reading(g,'Hz',440,1))
  check('audio_amplitude',g=>reading(g,'dB',20*Math.log10(.3),.1))
  check('audio_scope',g=>assert(Math.abs(g.max-.3)<.001 && Math.abs(g.min+.3)<.001))
  check('acoustic_stopwatch',g=>reading(g,'s',.25,.001))
  check('doppler',(f,v)=>{
    assert.equal(f.unit,'Hz')
    assert.equal(v.unit,'m/s')
    assert(Math.abs(f.min-1020)<.2 && Math.abs(f.max-1020)<.2)
    const speed=340*(1-1000/1020)
    assert(Math.abs(v.min-speed)<.05 && Math.abs(v.max-speed)<.05)
  })
  for(const [name,unit,min,max] of [['gyroscope','rad/s',-1,1],['accelerometer','m/s²',-1,1],
    ['linear_accelerometer','m/s²',-1,1],['light','lx',400,500],['pressure','hPa',997,1003]]) {
    check(name,g=>{
      assert.equal(g.unit,unit,name)
      assert(Math.abs(g.min-min)<1e-6 && Math.abs(g.max-max)<1e-6,name+' range')
    })
  }
  console.log('PASS numeric references for '+checked+' locally supplied experiments')
}
