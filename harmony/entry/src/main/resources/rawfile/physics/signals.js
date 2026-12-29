// Host-independent analysis. Samples use seconds and the units in shared/physics/BRIDGE.md.
(function (host, make) {
  'use strict'
  const api = make()
  if (typeof module === 'object' && module.exports) module.exports = api
  else host.InkSignals = api
})(typeof window !== 'undefined' ? window : this, function () {
  'use strict'
  const finite = x => Number.isFinite(x) && Math.abs(x) <= 1e12
  const clamp = (v, a, b) => Math.min(b, Math.max(a, v))
  const last = a => a[a.length - 1]
  const safe = (s, n, fallback = '') => Array.from(String(s || '').replace(/[\x00-\x1f\x7f-\x9f\u202a-\u202e\u2066-\u2069]/g, '').trim()).slice(0, n).join('') || fallback
  const round = value => Number(value.toPrecision(10))
  const specs = []
  function add(group, id, zh, en, sources, unit, labels, formula = '') {
    specs.push({ group, id, zh, en, sources: sources ? sources.split(' ') : [], unit, labels, formula })
  }
  add('motion', 'pendulum', '单摆', 'Pendulum', 'gyro', 'rad/s', 'ω', 'T = 2π√(L/g)')
  add('motion', 'spring', '弹簧振子', 'Spring', 'acceleration', 'm/s²', 'a', 'k = 4π²m/T²')
  add('motion', 'tilt', '倾角仪', 'Inclination', 'acceleration', '°', 'α β')
  add('motion', 'elevator', '电梯运动', 'Elevator', 'pressure acceleration', ['m','m/s','m/s²'], 'h v a')
  add('motion', 'roll', '滚动测量', 'Roll', 'gyro', ['rad','m','m/s'], 'θ s v', 's = rθ')
  add('motion', 'centrifugal', '向心加速度', 'Centrifugal acceleration', 'gyro linear', ['rad/s','m/s²','m'], 'ω a r', 'a = ω²r')
  add('motion', 'collision', '非弹性碰撞', 'Inelastic collision', 'audio', '', 'A')
  add('motion', 'accFFT', '加速度频谱', 'Acceleration spectrum', 'acceleration', 'm/s²', 'X Y Z')
  add('motion', 'motionClock', '运动秒表', 'Motion stopwatch', 'acceleration', 'm/s²', 'Δa')
  add('sound', 'scope', '示波器', 'Audio scope', 'audio', '', 'A')
  add('sound', 'spectrum', '声音频谱', 'Audio spectrum', 'audio', 'dBFS', 'A')
  add('sound', 'amplitude', '声音振幅', 'Audio amplitude', 'audio', 'dBFS', 'RMS Peak')
  add('sound', 'correlation', '声音自相关', 'Audio autocorrelation', 'audio', '', 'ρ')
  add('sound', 'pitch', '频率记录', 'Frequency history', 'audio', 'Hz', 'f')
  add('sound', 'doppler', '多普勒效应', 'Doppler effect', 'audio', ['Hz','m/s'], 'f v', 'v = c(1 − f₀/f)')
  add('sound', 'acousticClock', '声学秒表', 'Acoustic stopwatch', 'audio', '', 'A')
  add('sound', 'sonar', '声呐测距', 'Sonar', 'audio', '', 'ρ', 'd = cΔt/2')
  add('sound', 'tone', '信号发生器', 'Tone generator', '', '', 'A')
  add('field', 'magFFT', '磁场频谱', 'Magnetic spectrum', 'magnetic', 'µT', 'X Y Z')
  add('field', 'magRuler', '磁力尺', 'Magnetic ruler', 'magnetic', ['µT','m'], 'B r', 'B ∝ 1/r³')
  add('field', 'lightClock', '光学秒表', 'Optical stopwatch', 'light', 'lx', 'E')
  add('field', 'proximityClock', '距离秒表', 'Proximity stopwatch', 'proximity', 'cm', 'd')
  add('field', 'altimeter', '气压高度计', 'Barometric altitude', 'pressure', 'm', 'h')
  for (const [id, zh, en, unit, labels] of [
    ['acceleration','加速度（含重力）','Acceleration with gravity','m/s²','X Y Z Σ'],
    ['linear','线性加速度','Linear acceleration','m/s²','X Y Z Σ'],
    ['gravity','重力','Gravity','m/s²','X Y Z Σ'],
    ['gyro','陀螺仪','Gyroscope','rad/s','X Y Z Σ'],
    ['magnetic','磁场','Magnetic field','µT','X Y Z Σ'],
    ['light','环境光','Light','lx','E'], ['proximity','距离','Proximity','cm','d'],
    ['pressure','气压','Pressure','hPa','p'], ['temperature','温度','Temperature','°C','T'],
    ['humidity','相对湿度','Relative humidity','%','RH'], ['steps','计步器','Step counter','','N'],
    ['location','卫星定位','GPS location',['°','°','m','m/s','m'],'Lat Lon h v ±'],
    ['rotation','旋转矢量','Rotation vector','','X Y Z W'],
    ['orientation','设备方向','Orientation','°','Azimuth Pitch Roll'],
    ['camera','相机测量','Camera measurements','','Y'], ['depth','深度','Depth','m','d']
  ]) add('raw', id, zh, en, id, unit, labels)

  // One picker for the three read-only Environmental Sensing characteristics.
  // Each choice owns a distinct engine and a single physical unit.
  const environment = [
    ['bluetooth','temperature','蓝牙温度','Bluetooth temperature','°C','T',-273.15,327.67],
    ['bluetoothHumidity','humidity','蓝牙相对湿度','Bluetooth relative humidity','%','RH',0,100],
    ['bluetoothPressure','pressure','蓝牙气压','Bluetooth pressure','hPa','p',0,4294967.294]
  ].map(([id,bleMetric,zh,en,unit,labels,min,max])=>({
    id,bleMetric,zh,en,unit,labels,min,max,group:'raw',sources:['bluetooth'],hints:{rate:1}
  }))
  specs.push(environment[0])
  const lookup = id => specs.find(it => it.id === id) || environment.find(it=>it.id===id)
  function validEnvironmentReading(metric,value) {
    const sensor=environment.find(s=>s.bleMetric===metric)
    return !!sensor && finite(value) && value>=sensor.min && value<=sensor.max
  }
  const defaults = { mass: 0.1, radius: 0.05, length: 0.5, baseFrequency: 1000, soundSpeed: 343,
    duration: 1, amplitude: 0.08, endFrequency: 1000, threshold: 0.12, debounce: 0.12,
    axis: -1, reference: 50, magneticOffset: 0, pressure: 1013.25, filter: 1, fft: 2048 }
  const fields = { acceleration:3, linear:3, gravity:3, gyro:3, magnetic:3, rotation:4, orientation:3, location:5, camera:7 }
  const norm = row => Math.hypot(row[1], row[2], row[3])
  const db = v => 20 * Math.log10(Math.max(v, 1e-8))
  const title = (spec, zh) => zh ? spec.zh : spec.en
  const unit = (spec, i) => Array.isArray(spec.unit) ? spec.unit[i] || '' : spec.unit

  class Ring {
    constructor(capacity = 60000) {
      this.capacity = capacity
      this.rows = []
      this.head = 0
      this.total = 0
    }
    push(row) {
      if (this.rows.length < this.capacity) this.rows.push(row)
      else { this.rows[this.head] = row; this.head = (this.head + 1) % this.capacity }
      this.total++
    }
    get length() { return this.rows.length }
    at(i) { return this.rows[(this.head + (i < 0 ? this.length + i : i)) % this.length] }
    tail(n = this.length) {
      const count = Math.min(this.length, n)
      const data = new Array(count)
      for (let i=0; i<count; i++) data[i] = this.at(this.length - count + i)
      return data
    }
  }

  function stats(y, x) {
    if (!y.length) return null
    let min=Infinity, max=-Infinity, mean=0, square=0, variance=0, xm=0, xx=0, xy=0, area=0
    for (let i=0; i<y.length; i++) {
      let value=y[i], t=x ? x[i] : i, dy=value-mean, dx=t-xm
      min=Math.min(min,value); max=Math.max(max,value); square+=value*value
      xm+=dx/(i+1); mean+=dy/(i+1)
      variance+=dy*(value-mean); xx+=dx*(t-xm); xy+=dx*(value-mean)
      if (i>0) area+=0.5*(y[i]+y[i-1])*(x ? t-x[i-1] : 1)
    }
    const slope=xx>0 ? xy/xx : 0
    return { min,max,mean,rms:Math.sqrt(square/y.length),sd:Math.sqrt(Math.max(0,variance/y.length)),
      slope,intercept:mean-slope*xm,area,latest:last(y),length:y.length }
  }

  // Iterative radix-2 transform. Inverse scaling is applied once after the butterflies.
  function fft(real, imag, inverse=false) {
    const n=real.length
    if (!n || n>262144 || (n & (n-1)) !== 0 || imag.length!==n) throw new RangeError('FFT length')
    for (let i=1,j=0; i<n; i++) {
      let b=n>>1
      while (j & b) { j^=b; b>>=1 }
      j^=b
      if (i<j) {
        const r=real[i], m=imag[i]
        real[i]=real[j]; imag[i]=imag[j]; real[j]=r; imag[j]=m
      }
    }
    for (let size=2; size<=n; size<<=1) {
      const angle=(inverse ? 2 : -2)*Math.PI/size, wr=Math.cos(angle), wi=Math.sin(angle)
      for (let start=0; start<n; start+=size) {
        let xr=1, xi=0
        for (let j=start; j<start+size/2; j++) {
          const k=j+size/2, tr=real[k]*xr-imag[k]*xi, ti=imag[k]*xr+real[k]*xi
          real[k]=real[j]-tr; imag[k]=imag[j]-ti; real[j]+=tr; imag[j]+=ti
          const temp=xr*wr-xi*wi
          xi=xr*wi+xi*wr; xr=temp
        }
      }
    }
    if (inverse) for (let i=0; i<n; i++) { real[i]/=n; imag[i]/=n }
  }
  function parabolic(a, i) {
    if (i<=0 || i>=a.length-1) return i
    const d=a[i-1]-2*a[i]+a[i+1]
    return i+(d ? clamp(0.5*(a[i-1]-a[i+1])/d,-0.5,0.5) : 0)
  }
  function spectrum(values, rate, size=2048) {
    const n=2**Math.floor(Math.log2(Math.min(32768,values.length,size)))
    if (n<8 || !(rate>0)) return {x:[], y:[], frequency:0}
    const real=new Float64Array(n), imag=new Float64Array(n)
    const sample=values.slice(-n), mean=stats(sample).mean
    let weight=0
    for (let i=0; i<n; i++) {
      const w=0.5-0.5*Math.cos(2*Math.PI*i/(n-1))
      real[i]=(sample[i]-mean)*w; weight+=w
    }
    fft(real,imag)
    let peak=1
    const x=[],y=[]
    for (let i=0;i<=n/2;i++) {
      x.push(rate*i/n)
      y.push(Math.hypot(real[i],imag[i])*(i===0 || i===n/2 ? 1 : 2)/weight)
      if (y[i]>y[peak]) peak=i
    }
    return {x,y,frequency:y[peak]>1e-8 ? parabolic(y,peak)*rate/n : 0}
  }
  function correlation(values, rate, size=4096) {
    const input=values.slice(-Math.min(size,32768))
    if (input.length<8 || !(rate>0)) return {x:[],y:[],frequency:0}
    const n=2**Math.ceil(Math.log2(input.length*2)), mean=stats(input).mean
    const r=new Float64Array(n), k=new Float64Array(n)
    for (let i=0;i<input.length;i++) r[i]=input[i]-mean
    fft(r,k)
    for (let i=0;i<n;i++) { r[i]=r[i]*r[i]+k[i]*k[i]; k[i]=0 }
    fft(r,k,true)
    const x=[],y=[]
    for (let i=0;i<input.length/2;i++) { x.push(i/rate); y.push(r[0]>1e-10 ? r[i]/r[0] : 0) }
    let peak=0
    for (let i=2;i<y.length-1;i++) {
      if (y[i]>0.25 && y[i]>y[i-1] && y[i]>=y[i+1]) { peak=i; break }
    }
    return {x,y,frequency:peak ? rate/parabolic(y,peak) : 0}
  }
  function period(x,y) {
    if (y.length<6) return 0
    const {mean,sd}=stats(y)
    if (sd<1e-6) return 0
    let armed=false
    const crossings=[]
    for(let i=1;i<y.length;i++) {
      if (y[i]<mean-sd*0.4) armed=true
      if (armed && y[i]>=mean && y[i-1]<mean) {
        crossings.push(x[i-1]+(mean-y[i-1])*(x[i]-x[i-1])/(y[i]-y[i-1]))
        armed=false
      }
    }
    const intervals=crossings.slice(1).map((t,i)=>t-crossings[i]).filter(t=>t>0).sort((a,b)=>a-b)
    return intervals.length ? (intervals[Math.floor(intervals.length/2)]+intervals[(intervals.length-1)>>1])/2 : 0
  }

  function series(spec, zh, rows, labels=spec.labels.split(' ')) {
    const channels=labels.map((name,i)=>({name,unit:unit(spec,i),values:[]}))
    const x=[]
    for (const row of rows) {
      if (row.length!==labels.length+1 || !row.every(finite)) continue
      x.push(row[0])
      for(let i=0;i<channels.length;i++) channels[i].values.push(row[i+1])
    }
    return {title:title(spec,zh),xName:zh?'时间':'Time',xUnit:'s',x,channels,metrics:[]}
  }
  function pulseIndex(y, from, until, min) {
    let k=-1
    for(let i=from;i<until && i<y.length;i++) if (y[i]>min && (k<0 || y[i]>y[k])) k=i
    return k
  }
  function strongest(rows, option) {
    if (Number.isInteger(option) && option>=0 && option<3) return option+1
    const deviations=[1,2,3].map(i=>stats(rows.map(r=>r[i])).sd)
    return deviations.indexOf(Math.max(...deviations))+1
  }
  function uniform(rows, column) {
    if(rows.length<2) return []
    const t0=rows[0][0], dt=(last(rows)[0]-t0)/(rows.length-1)
    let j=1
    return rows.map((r,i)=>{
      const t=t0+i*dt
      while (j<rows.length-1 && rows[j][0]<t) j++
      const a=rows[j-1], b=rows[j]
      return a[column]+(b[column]-a[column])*clamp((t-a[0])/(b[0]-a[0]),0,1)
    })
  }
  function chirp(rate, duration, f0, f1) {
    const n=Math.max(1,Math.min(384000,Math.round(rate*duration))), data=new Array(n)
    for(let i=0;i<n;i++){
      const t=i/rate
      data[i]=Math.sin(2*Math.PI*(f0*t+(f1-f0)*t*t/(2*duration)))
    }
    return data
  }
  // Matched-filter response of the emitted sweep. Ignore the direct sound when locating echoes.
  function echo(samples, rate, speed, f0=1200, f1=5200, duration=0.012) {
    const input=samples.slice(-Math.min(32768,Math.ceil(rate*0.5)))
    const pulse=chirp(rate,duration,f0,f1)
    if (input.length<pulse.length*2) return {x:[],y:[],distance:0}
    const n=2**Math.ceil(Math.log2(input.length+pulse.length))
    const a=new Float64Array(n), b=new Float64Array(n), c=new Float64Array(n), d=new Float64Array(n)
    a.set(input);c.set(pulse);fft(a,b);fft(c,d)
    for(let i=0;i<n;i++) {
      const r=a[i]*c[i]+b[i]*d[i]
      b[i]=b[i]*c[i]-a[i]*d[i];a[i]=r
    }
    fft(a,b,true)
    const abs=Array.from(a.slice(0,input.length-pulse.length+1),Math.abs)
    const direct=pulseIndex(abs,0,abs.length,pulse.length*0.002)
    if(direct<0) return {x:[],y:[],distance:0}
    const y=abs.slice(direct,direct+Math.round(rate*0.1)).map(v=>v/abs[direct])
    const x=y.map((_,i)=>i*speed/(2*rate))
    const second=pulseIndex(y,Math.max(2,Math.ceil(rate*0.0015)),y.length,0.07)
    return {x,y,distance:second<0 ? 0 : parabolic(y,second)*speed/(2*rate)}
  }

  class Engine {
    constructor(definition, options={}, zh=true) {
      this.spec=typeof definition==='string'?lookup(definition):definition
      if(!this.spec) throw new Error('Unknown experiment')
      this.opts=Object.assign({},defaults,options)
      this.zh=zh
      this.buffers=new Map()
      this.derived=new Ring()
      this.events=new Ring(1024)
      this.resetState()
    }
    resetState(){
      this.lastEvent=-Infinity; this.armed=true; this.nextBlock=0; this.rate=0
      this.firstPressure=0; this.angle=0; this.initialStep=null; this.dropped=0
    }
    ingest(source,rows,details) {
      if (!this.spec.sources.includes(source) || !Array.isArray(rows)) return 0
      const audio=source==='audio', size=fields[source] || 1
      if(!this.buffers.has(source)) this.buffers.set(source,new Ring(audio?131072:60000))
      const buffer=this.buffers.get(source)
      const aligned=Array.isArray(details) && details.length===rows.length
      let added=0
      for (let index=0;index<rows.length;index++) {
        const row=rows[index]
        if (!Array.isArray(row) || row.length !== size+1 || !row.every(finite) || row[0]<0 ||
            (buffer.length && row[0]<=buffer.at(-1)[0])) { this.dropped++; continue }
        if(source==='bluetooth'&&!validEnvironmentReading(this.spec.bleMetric,row[1])){this.dropped++;continue}
        if(source==='camera'&&(row[5]<0||row[5]>=360||
            row.some((v,i)=>i!==0&&i!==5&&(v<0||v>1)))){this.dropped++;continue}
        if((source==='pressure'||source==='depth') && row[1]<=0) { this.dropped++; continue }
        if(!this.firstPressure && source==='pressure') this.firstPressure=row[1]
        if(source==='steps' && this.initialStep===null) this.initialStep=row[1]
        const copy=row.slice()
        // Native optical measurements already average one patch. Never
        // smooth hue linearly through red or detach values from exposure.
        if (!audio && source!=='camera' && source!=='bluetooth' && buffer.length && this.opts.filter<1) {
          const alpha=clamp(this.opts.filter,0.01,1)
          for(let i=1;i<copy.length;i++) copy[i]=buffer.at(-1)[i]*(1-alpha)+copy[i]*alpha
        }
        this.measure(source,copy,buffer,aligned?details[index]:undefined)
        buffer.push(copy);added++
      }
      return added
    }
    measure(source,row,buffer){
      const id=this.spec.id, o=this.opts, t=row[0], primary=source===this.spec.sources[0]
      if(!primary) return
      if(id==='roll') {
        const axis=o.axis<0 ? 0 : o.axis+1
        const speed=r=>axis?r[axis]:norm(r)
        const v=speed(row)
        if(buffer.length) this.angle+=(t-buffer.at(-1)[0])*(v+speed(buffer.at(-1)))/2
        this.derived.push([t,this.angle,this.angle*o.radius,v*o.radius])
      }
      if(id.endsWith('Clock') || id==='collision'){
        const level=id==='motionClock'?Math.abs(norm(row)-9.80665):id==='proximityClock'?-row[1]:Math.abs(row[1])
        const threshold=id==='proximityClock'?-o.threshold:o.threshold
        if(level<threshold-Math.abs(threshold)*0.1) this.armed=true
        if(this.armed && level>=threshold && t-this.lastEvent>=o.debounce){
          this.events.push(t); this.lastEvent=t;this.armed=false
        }
      }
    }
    audio(t,rate,samples) {
      if(!Number.isInteger(rate)||rate<8000||rate>48000||!finite(t)||!Array.isArray(samples)||
          !samples.length||samples.length>4096||!samples.every(a=>finite(a)&&Math.abs(a)<=1)) return 0
      if (this.rate && this.rate!==rate) { this.buffers.delete('audio');this.nextBlock=0 }
      this.rate=rate
      const count=this.ingest('audio',samples.map((v,i)=>[t+i/rate,v]))
      if (!count) return 0
      const id=this.spec.id, buffer=this.buffers.get('audio')
      if (id==='amplitude' || id==='collision' || id==='acousticClock') {
        const a=stats(samples), peak=Math.max(a.max,-a.min)
        this.derived.push(id==='amplitude'?[t,db(a.rms),db(peak)]:[t,peak])
      }
      if ((id==='pitch'||id==='doppler') && t>=this.nextBlock && buffer.length>=256){
        const f=spectrum(buffer.tail(this.opts.fft).map(r=>r[1]),rate,this.opts.fft).frequency
        if (f>0) this.derived.push(id==='pitch'?[t,f]:[t,f,this.opts.soundSpeed*(1-this.opts.baseFrequency/f)])
        this.nextBlock=t+0.05
      }
      return count
    }
    view(limit=60000){
      const s=this.spec, o=this.opts, zh=this.zh, id=s.id, b=this.buffers.get(s.sources[0])
      let data=series(s,zh,[])
      if(id==='tone') {
        const freq=o.baseFrequency, end=o.endFrequency||freq, sr=48000
        const pulse=chirp(sr,o.duration,freq,end)
        data=series(s,zh,pulse.slice(0,Math.min(4800,Math.ceil(sr*6/freq))).map((a,i)=>[i/sr,a*o.amplitude]))
        data.metrics.push(['f₀',freq,'Hz'],['f₁',end,'Hz']); return data
      }
      if(!b || !b.length) return data
      if(typeof s.analyze==='function') return s.analyze(this.buffers,o,zh,limit)
      const audio=s.sources[0]==='audio', transform=['accFFT','magFFT','spectrum','correlation','sonar'].includes(id)
      const rows=b.tail(transform ? (id==='sonar'?32768:o.fft) : audio ? 4096 : limit)
      const a=rows[0], z=last(rows)
      const rate=audio ? this.rate : (rows.length-1)/(z[0]-a[0])
      const other=this.buffers.get(s.sources[1])
      const metrics=[]
      if (transform) {
        if(rows.length<8) return data
        const xName=id==='correlation'?(zh?'延迟':'Lag'):id==='sonar'?(zh?'距离':'Distance'):(zh?'频率':'Frequency')
        data.xName=xName; data.xUnit=id==='correlation'?'s':id==='sonar'?'m':'Hz'
        data.channels.forEach((channel,i)=>{
          const y=audio?rows.map(r=>r[1]):uniform(rows,i+1)
          const output=id==='sonar'?echo(y,rate,o.soundSpeed):id==='correlation'?correlation(y,rate,o.fft):spectrum(y,rate,o.fft)
          channel.values=id==='spectrum'?output.y.map(db):output.y
          data.x=output.x
          if(output.frequency>0) metrics.push(['f'+(audio?'':' '+channel.name),output.frequency,'Hz'])
          if(output.distance>0) metrics.push(['d',output.distance,'m'])
        })
      } else if (['pitch','doppler','roll','collision','amplitude','acousticClock'].includes(id)) {
        data=series(s,zh,this.derived.tail(limit))
      } else if(id==='pendulum' || id==='spring'){
        const axis=strongest(rows,o.axis)
        data=series(s,zh,rows.map(r=>[r[0],r[axis]]),[s.labels+' '+['X','Y','Z'][axis-1]])
        const T=period(data.x,data.channels[0].values)
        if(T>0) {
          metrics.push(['T',T,'s'],['f',1/T,'Hz'])
          if(id==='spring') metrics.push(['k',4*Math.PI**2*o.mass/T**2,'N/m'])
          else metrics.push(['g',4*Math.PI**2*o.length/T**2,'m/s²'],['L',9.80665*T**2/(4*Math.PI**2),'m'])
        }
      } else {
        const p0=id==='altimeter'?o.pressure:this.firstPressure
        const altitude=p=>44330*(1-(p/p0)**0.19029496)
        const secondary=other ? other.tail(limit) : []
        if(s.sources.length>1 && !secondary.length) return data
        let j=0,k=0
        data=series(s,zh,rows.map((r,i)=>{
          const [t,x,y,z]=r
          while(j<secondary.length-1 && Math.abs(secondary[j+1][0]-t)<Math.abs(secondary[j][0]-t)) j++
          if(secondary.length && Math.abs(secondary[j][0]-t)>0.5) return []
          switch(id) {
            case 'tilt':return [t,180/Math.PI*Math.atan2(-x,Math.hypot(y,z)),180/Math.PI*Math.atan2(y,z)]
            case 'altimeter':return [t,altitude(x)]
            case 'elevator':{
              while(k<i-1 && rows[k+1][0]<t-0.5) k++
              return [t,altitude(x),i===k?0:(altitude(x)-altitude(rows[k][1]))/(t-rows[k][0]),norm(secondary[j])-9.80665]
            }
            case 'centrifugal':{
              const w=norm(r), a=norm(secondary[j])
              return [t,w,a,w>0.1?a/(w*w):0]
            }
            case 'magRuler':{
              const m=Math.abs(norm(r)-o.magneticOffset)
              return m>0.001?[t,norm(r),o.radius*Math.cbrt(o.reference/m)]:[]
            }
            case 'motionClock':return [t,Math.abs(norm(r)-9.80665)]
            case 'acceleration':case 'linear':case 'gravity':case 'magnetic':case 'gyro':return [...r,norm(r)]
            case 'camera':return [t,x]
            case 'steps':return [t,x-this.initialStep]
            default:return r
          }
        }))
      }
      if(this.events.length) {
        const times=this.events.tail()
        metrics.push(['N',this.events.total,''])
        if(times.length>1) metrics.push(['Δt',last(times)-times[times.length-2],'s'],['Σt',last(times)-times[0],'s'])
        if(id==='collision' && times.length>2){
          const t1=times[times.length-2]-times[times.length-3],t2=last(times)-times[times.length-2]
          metrics.push(['e',t2/t1,''],['h',9.80665*t2*t2/8,'m'])
        }
        data.markers=times
      }
      data.metrics=metrics.filter(item=>finite(item[1]))
      data.rate=finite(rate)?rate:0; data.total=b.total; data.dropped=this.dropped
      return data
    }
  }

  // Keep the endpoints and choose real samples that preserve each channel's extrema.
  // Use a common x axis and a separate y scale for each unit. Values and
  // channel order stay untouched for insertion, sampling and export.
  // Grid lines stay on round values during pan and zoom. Generate integer
  // multiples, including exact zero, instead of repeatedly adding a floating step.
  function ticks(min,max,target=5) {
    const span=max-min
    if(!(span>0) || !Number.isFinite(span) || !Number.isFinite(target))return []
    target=clamp(Math.round(target),2,12)
    const step0=span/target
    const power=Math.floor(Math.log10(step0))
    const magnitude=10**power
    const ratio=step0/magnitude
    const factor=ratio<1.5?1:ratio<2.25?2:ratio<3.75?2.5:ratio<7.5?5:10
    const step=magnitude*factor
    const fallback=()=>[min,max].map(value=>({value,label:String(value)}))
    if(!(step>0) || !Number.isFinite(step))return fallback()
    const first=Math.ceil(min/step-1e-9),last=Math.floor(max/step+1e-9)
    if(!Number.isSafeInteger(first)||!Number.isSafeInteger(last)||last-first>24)return fallback()
    const ticks=[]
    for(let i=first;i<=last;i++){
      const value=i===0?0:Number((i*step).toPrecision(Math.min(17,String(Math.abs(i)).length+2)))
      if(!Number.isFinite(value) || value<min || value>max || ticks.length && value<=ticks.at(-1).value)continue
      const a=Math.abs(value)
      const label=a!==0&&(a>=1e6||a<1e-4)?value.toExponential().replace('e+','e'):String(value)
      ticks.push({value,label})
    }
    return ticks.length>1?ticks:fallback()
  }
  function scales(channels, top, bottom, preferredGap=24) {
    const groups=new Map()
    for (const [index,c] of channels.entries()) {
      const unit=c.unit||''
      if(!groups.has(unit))groups.set(unit,{unit,indices:[],min:Infinity,max:-Infinity})
      const group=groups.get(unit)
      group.indices.push(index)
      for(const value of c.values) {
        if(value<group.min)group.min=value
        if(value>group.max)group.max=value
      }
    }
    const n=groups.size
    if(!n || bottom<=top)return []
    const gap=n===1?0:Math.min(preferredGap,(bottom-top)/(n*4))
    const height=(bottom-top-gap*(n-1))/n
    return Array.from(groups.values(),(group,index)=>{
      const start=top+index*(height+gap),end=start+height
      const pad=(group.max-group.min)*.09||Math.max(.5,Math.abs(group.max)*.05)
      const min=group.min-pad,max=group.max+pad
      return {...group,top:start,bottom:end,min,max,gap,
        y:value=>end-(value-min)*height/(max-min)}
    })
  }
  function nearest(x,value) {
    let best=0
    for(let i=1;i<x.length;i++)if(Math.abs(x[i]-value)<Math.abs(x[best]-value))best=i
    return best
  }
  function indices(data,max=256) {
    const n=data.x.length
    if(n<=max) return Array.from({length:n},(_,i)=>i)
    const bins=Math.max(1,Math.floor((max-2)/(data.channels.length*2)))
    const keep=new Set([0,n-1])
    for(let j=0;j<bins;j++) {
      const lo=1+Math.floor(j*(n-2)/bins), hi=1+Math.floor((j+1)*(n-2)/bins)
      for(const c of data.channels) {
        let a=lo,b=lo
        for(let i=lo+1;i<hi;i++){
          if(c.values[i]<c.values[a]) a=i
          if(c.values[i]>c.values[b]) b=i
        }
        keep.add(a);keep.add(b)
      }
    }
    return Array.from(keep).sort((a,b)=>a-b)
  }
  function valid(data,limit=65536) {
    return data && Array.isArray(data.x) && data.x.length>0 && data.x.length<=limit && data.x.every(finite) &&
      Array.isArray(data.channels) && data.channels.length>=1 && data.channels.length<=6 &&
      data.channels.every(c=>c && Array.isArray(c.values) && c.values.length===data.x.length && c.values.every(finite))
  }
  function dataset(data,seq) {
    if(!valid(data)||!Number.isInteger(seq)||seq<1||seq>2147483647) throw new Error('Invalid chart')
    const snapshot={v:1,seq,title:safe(data.title,80,'Lab'),running:false,xName:safe(data.xName,32,'x'),
      xUnit:safe(data.xUnit,16),x:data.x.slice(),channels:data.channels.map(c=>({
        name:safe(c.name,32,'y'),unit:safe(c.unit,16),values:c.values.slice()
      }))}
    if(new TextEncoder().encode(JSON.stringify(snapshot)).length>4*1024*1024)throw new RangeError('Chart too large')
    return snapshot
  }
  function frame(data, seq, running=false) {
    if(!valid(data)||!Number.isInteger(seq)||seq<1||seq>2147483647) throw new Error('Invalid frame')
    const idx=indices(data)
    const select=array=>idx.map(i=>round(array[i]))
    return {v:1,seq,title:safe(data.title,80,'Lab'),running:!!running,xName:safe(data.xName,32,'x'),
      xUnit:safe(data.xUnit,16),x:select(data.x),channels:data.channels.map(c=>({
        name:safe(c.name,32,'y'),unit:safe(c.unit,16),values:select(c.values)
      }))}
  }
  return { Engine, Ring, specs, lookup, defaults, fields, title, unit, series, safe, finite, clamp,
    environment, validEnvironmentReading,
    stats, fft, spectrum, correlation, period, chirp, echo, ticks, scales, nearest, indices, valid, frame, dataset }
})
