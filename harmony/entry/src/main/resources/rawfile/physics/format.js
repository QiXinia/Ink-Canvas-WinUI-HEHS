// A local .phyphox file is data. No markup is attached to the page, no code is
// evaluated, and reading a file cannot start a sensor, a network request or audio.
(function (host, make) {
  'use strict'
  if (typeof module === 'object' && module.exports) module.exports = make(require('./signals.js'),require('./analysis.js'))
  else host.InkExperiments = make(host.InkSignals,host.InkAnalysis)
})(typeof window !== 'undefined' ? window : this, function (S,A) {
  'use strict'
  const fail = (reason = 'invalid') => { throw new Error(reason) }
  const unsupported = () => fail('unsupported')
  const budget = () => fail('budget')
  const last = a => a[a.length-1]
  const children = (el,tag) => el ? Array.from(el.children).filter(x => !tag || x.localName === tag) : []
  const single = (el,tag) => {
    const items = children(el,tag)
    if (items.length > 1) fail()
    return items[0]
  }
  const name = el => {
    if (!el || el.children.length) fail()
    const v = el.textContent.trim()
    if (!v || v.length > 160 || /[\x00-\x1f\x7f]/.test(v)) fail()
    return v
  }
  const attr = (el,k,def='') => el && el.hasAttribute(k) ? el.getAttribute(k).trim() : def
  const bool = (el,k,def=false) => {
    const v = attr(el,k,null)
    if (v === null) return def
    if (!/^(?:true|false)$/i.test(v)) fail()
    return v.toLowerCase() === 'true'
  }
  const numeric = s => {
    if (!/^[+-]?(?:\d+\.?\d*|\.\d+)(?:e[+-]?\d+)?$/i.test(s) || !Number.isFinite(Number(s))) fail()
    return Number(s)
  }
  const num = (el,k,def,min=-1e12,max=1e12,integer=false) => {
    const value = attr(el,k,null)
    if (value === null) return def
    const n = numeric(value)
    if (n < min || n > max || (integer && !Number.isInteger(n))) fail()
    return n
  }
  const sensorIds = new Map([
    ['accelerometer','acceleration'],['linear_acceleration','linear'],['gyroscope','gyro'],
    ['magnetic_field','magnetic'],['pressure','pressure'],['light','light'],['gravity','gravity'],
    ['proximity','proximity'],['temperature','temperature'],['humidity','humidity'],['attitude','rotation']
  ])
  const units = new Map([['@second','s'],['@seconds','s'],['@meter','m'],['@hertz','Hz'],
    ['@radian','rad'],['@degree','°'],['@meter_per_second','m/s'],['@meter_per_second_squared','m/s²']])
  for(const [name,symbol] of Object.entries({
    meter_per_square_second:'m/s²',radian_per_second:'rad/s',arbitrary_unit:'a.u.',micro_tesla:'µT',
    milli_second:'ms',centi_meter:'cm',milli_meter:'mm',nano_meter:'nm',percent:'%',lux:'lx',decibel:'dB',
    degree_celsius:'°C',hecto_pascal:'hPa',kilo_meter_per_hour:'km/h',kilo_meter:'km',
    milli_tesla:'mT',minute:'min',hour:'h',joule:'J',watt:'W',newton:'N',kilogram:'kg',kilohertz:'kHz'
  }))units.set('@'+name,symbol)
  const unit = s => S.safe(units.get(s) || s,16)
  const maxBuffers = 256, maxCapacity = 1048576, viewLimit = 65536
  const flagKeys = ['floor','ceil','deg','less','greater','equal','multiple','dropIncomplete',
    'descending','averageX','averageY','sumY','falling','linearTime']
  const cycles = text => {
    if (text === '') return () => true
    if (text.length > 384) budget()
    const ranges = text.split(/\s+/).map(range => {
      if (!/^(?:\d{1,9}|\d{1,9}-\d{0,9}|-\d{1,9})$/.test(range)) fail()
      const [a,b] = range.split('-')
      const lo = Number(a), hi = b === undefined ? lo : b === '' ? Infinity : Number(b)
      if (lo > hi) fail()
      return [lo,hi]
    })
    return cycle => ranges.some(([a,b]) => cycle >= a && cycle <= b)
  }
  function parseModule(node,ref) {
    const kind = node.localName
    const options = Object.create(null)
    for (const k of flagKeys) if (node.hasAttribute(k)) options[k] = bool(node,k)
    for (const k of ['formula','method','normalization','mode']) if (node.hasAttribute(k)) options[k] = attr(node,k)
    if (node.hasAttribute('sigma')) options.sigma = num(node,'sigma',3,1e-8,4096)
    if (children(node).some(el => !['input','output'].includes(el.localName))) unsupported()
    const inputs = children(node,'input').map(el => {
      const slot = attr(el,'as'), type = attr(el,'type','buffer')
      if (type === 'empty' && !el.textContent.trim() && !el.children.length) return {slot,values:[]}
      if (type === 'value') return {slot,values:[numeric(name(el))]}
      if (type !== 'buffer') fail()
      return {slot,id:ref(name(el)),keep:bool(el,'keep',!bool(el,'clear',true))}
    })
    const outputs = children(node,'output').map(el => ({
      slot:attr(el,'as'),id:ref(name(el)),append:bool(el,'append',!bool(el,'clear',true))
    }))
    if (new Set(outputs.map(o => o.id)).size !== outputs.length) fail()
    const compute = A.compile(kind,inputs.map(i=>i.slot),outputs.map(o=>o.slot),options)
    return {kind,inputs,outputs,compute,active:cycles(attr(node,'cycles'))}
  }
  function parseSensor(node,ref) {
    const audio = node.localName === 'audio', location = node.localName === 'location'
    if (!(audio || location || node.localName === 'sensor')) unsupported()
    const source = audio ? 'audio' : location ? 'location' : sensorIds.get(attr(node,'type'))
    if (!source || bool(node,'preferUncalibrated') || node.hasAttribute('nameFilter') || node.hasAttribute('typeFilter')) unsupported()
    const rate = num(node,'rate',audio ? 48000 : 0,0,48000,audio)
    if (audio && ![8000,16000,44100,48000].includes(rate)) unsupported()
    if (!audio && rate > 200) unsupported()
    const strategy = attr(node,'rateStrategy','auto')
    if (!['auto','request','generate','limit'].includes(strategy)) unsupported()
    const stride = num(node,'stride',1,1,65536,true)
    const available = audio ? ['out','rate'] : location ? ['t','lat','lon','z','v','accuracy'] :
      S.fields[source] ? ['t','x','y','z','abs'] : ['t','x']
    const columns = children(node).map(el => {
      if (el.localName !== 'output') unsupported()
      const component = attr(el,'component',audio ? 'out' : 'x')
      if (!available.includes(component)) unsupported()
      const index = audio ? (component === 'out' ? 1 : -1) : available.indexOf(component)
      return {id:ref(name(el)),component,index,absolute:component === 'abs' && source !== 'rotation'}
    })
    return {source,columns,rate,stride,strategy,average:bool(node,'average'),append:bool(node,'append')}
  }
  // Localized labels are text only. Buffer names and formulas never pass through translations.
  function language(root,locale){
    const key=tag=>String(tag).replace(/_/g,'-').toLowerCase()
    let tag=key(locale)
    if(/^zh(?:-|$)/.test(tag))tag=/hant|tw|hk|mo/.test(tag)?'zh-hant':'zh-hans'
    const options=children(single(root,'translations'),'translation')
    const current=options.find(el=>key(attr(el,'locale'))===tag) ||
      options.find(el=>key(attr(el,'locale'))===tag.split('-')[0])
    const map=new Map()
    for(const item of children(current,'string')){
      const from=attr(item,'original'),to=S.safe(item.textContent,420)
      if(from&&to)map.set(from,to)
    }
    const text=(s,limit=80)=>S.safe(map.get(s)||s,limit)
    const header=(name,n)=>S.safe(single(current,name)?.textContent,n)||text(single(root,name)?.textContent,n)
    return {text,header}
  }
  function parseViews(root,ref,local) {
    const graphs = [], metrics = [], controls = [], buttons = [], notes = []
    const translated=(el,n=80)=>local.text(attr(el,'label'),n)
    const valueRef=el=>ref(name(el))
    function maps(el,exact) {
      const entries=children(el,'map')
      if(entries.length>64)budget()
      return entries.map(m=>{
        if(m.children.length)unsupported()
        const label=local.text(m.textContent.trim(),100)
        if(exact) {
          if(!m.hasAttribute('value'))fail()
          return {value:num(m,'value',0),label}
        }
        const min=num(m,'min',-Infinity),max=num(m,'max',Infinity)
        if(max<min)fail()
        return {min,max,label}
      })
    }
    function addControl(el,kind,title,visible) {
      const toggle=kind==='toggle',slider=kind==='slider',menu=kind==='dropdown'
      const range=slider&&attr(el,'type')==='range'
      const outputs=children(el,'output')
      if(outputs.length!==(range?2:1)||children(el).some(c=>c.localName!=='output'&&(!menu||c.localName!=='map')))unsupported()
      if(slider&&!['','normal','range','single'].includes(attr(el,'type')))unsupported()
      const min=toggle?0:slider?num(el,'minValue',0):num(el,'min',bool(el,'signed',true)?-1e12:0)
      const max=toggle?1:slider?num(el,'maxValue',1):num(el,'max',1e12)
      const factor=num(el,'factor',1),step=slider?num(el,'stepSize',1,0):0
      const choices=menu?maps(el,true):[]
      if(menu&&(!choices.length||new Set(choices.map(v=>v.value)).size!==choices.length))fail()
      if(min>max||factor<=0||slider&&min===max)fail()
      if(range&&(new Set(outputs.map(valueRef)).size!==2||!['lowerValue','upperValue'].every(v=>outputs.some(o=>attr(o,'value')===v))))fail()
      const lower=outputs.find(o=>attr(o,'value')==='lowerValue')
      for(const out of outputs){
        const id=valueRef(out),edge=range?(out===lower?'lower':'upper'):''
        const value=range?(out===lower?min:max):num(el,'default',0)
        controls.push({kind,id,visible,toggle,min,max,factor,value,name:title||id,unit:unit(attr(el,'unit')),step,
          edge,other:range?valueRef(outputs.find(o=>o!==out)):null,choices,decimal:!toggle&&bool(el,'decimal',true)})
      }
    }
    function addButton(el,title,visible,view) {
      // Only allow local numeric buffer writes. Remote triggers, URLs and system actions are never forwarded.
      if(children(el).some(c=>!['input','output','map'].includes(c.localName)))unsupported()
      const inputs=children(el,'input'),outputs=children(el,'output')
      if(!inputs.length||inputs.length!==outputs.length||inputs.length>32)fail()
      const dynamic=el.hasAttribute('dynamicLabel')?ref(attr(el,'dynamicLabel')):null
      const writes=inputs.map((input,i)=>{
        const out=valueRef(outputs[i]),type=attr(input,'type','buffer')
        if(type==='buffer')return {out,from:valueRef(input)}
        if(type==='value')return {out,value:numeric(name(input))}
        if(type==='empty'&&!input.textContent.trim()&&!input.children.length)return {out,clear:true}
        unsupported()
      })
      buttons.push({name:title||writes[0].out,visible,view,dynamic,maps:maps(el,false),writes})
    }
    function visit(el,group,view) {
      const kind=el.localName,title=translated(el)
      const visible=el.hasAttribute('visibility')?ref(attr(el,'visibility')):null
      if(['view','group','grid','stack','horizontal','vertical'].includes(kind)){
        for(const child of children(el))visit(child,title||group,view)
      }else if(kind==='graph'){
        if(bool(el,'logX')||bool(el,'logY')||children(el,'output').length)unsupported()
        const xUnit=unit(attr(el,'unitX')),yUnit=unit(attr(el,'unitY')),byAxis=new Map()
        let x=null
        for(const axis of children(el)){
          if(axis.localName!=='input')unsupported()
          const id=valueRef(axis),role=attr(axis,'axis','y')
          if(role==='x')x=id
          else if(role==='y'){
            if(!byAxis.has(x))byAxis.set(x,[])
            const style=attr(axis,'style',attr(el,'style','lines'))
            if(!['lines','dots','vbars'].includes(style))unsupported()
            const series=byAxis.get(x)
            series.push({id,name:translated(axis,32)||local.text(id,32),unit:yUnit,style})
            if(series.length>6)unsupported()
          }else unsupported()
        }
        if(!byAxis.size)fail()
        for(const [id,series] of byAxis){
          if(series.length===1&&byAxis.size===1)series[0].name=local.text(attr(el,'labelY'),32)||series[0].name
          const label=title||group||series[0].name
          graphs.push({view,name:byAxis.size===1?label:label+' · '+series[0].name,x:id,
            xName:local.text(attr(el,'labelX'),32)||id||'n',xUnit,series})
        }
      }else if(kind==='value'){
        const id=valueRef(single(el,'input'))
        metrics.push({view,id,visible,name:title||id,unit:unit(attr(el,'unit')),factor:num(el,'factor',1),
          precision:num(el,'precision',null,0,12,true),scientific:bool(el,'scientific'),maps:maps(el,false)})
      }else if(['edit','toggle','slider','dropdown'].includes(kind))addControl(el,kind,title,visible)
      else if(kind==='button')addButton(el,title,visible,view)
      else if(kind==='info'){
        const note=local.text(title||el.textContent,320)
        if(note)notes.push(note)
      }else if(kind!=='separator')unsupported()
    }
    for(const [index,view] of children(single(root,'views')).entries()){
      if(view.localName!=='view')unsupported()
      const before=graphs.length,start=metrics.length
      visit(view,'',index)
      if(graphs.length===before&&metrics.length>start){
        // No common time axis exists for a dashboard. Use a real buffer as a
        // sample-index plot and keep the other values available as readouts.
        const first=metrics[start]
        graphs.push({view:index,name:translated(view)||first.name,x:null,xName:'n',xUnit:'',
          series:[{id:first.id,name:first.name,unit:first.factor===1?first.unit:''}]})
      }
    }
    if(graphs.length>24||metrics.length>64||controls.length>32||buttons.length>48||notes.length>64)budget()
    return {graphs,metrics,controls,buttons,notes}
  }
  function parse(xml,locale='') {
    if (typeof xml !== 'string' || xml.length > 4194304 || new TextEncoder().encode(xml).length > 4194304 ||
        typeof DOMParser === 'undefined') fail()
    if (/<\s*!(?:DOCTYPE|ENTITY)|<\?(?!xml\s)/i.test(xml)) fail()
    let n = 0
    for (let at = xml.indexOf('<'); at >= 0; at = xml.indexOf('<',at+1)) if (++n > 12000) budget()
    const doc = new DOMParser().parseFromString(xml.replace(/^\ufeff/,''),'application/xml')
    const root = doc.documentElement
    if (doc.doctype || !root || root.nodeName !== 'phyphox' || doc.getElementsByTagName('parsererror').length) fail()
    if (bool(root,'isLink')) unsupported()
    const walk = (node,depth) => {
      if (depth > 24 || node.attributes.length > 64) budget()
      if (node.namespaceURI !== root.namespaceURI || node.prefix ||
        ['script','network','bluetooth','camera','depth','audiooutput','iframe','image'].includes(node.localName.toLowerCase())) unsupported()
      for (const child of children(node)) walk(child,depth+1)
    }
    walk(root,0)
    const allowed = new Set(['title','category','description','icon','link','translations','data-containers','input',
      'analysis','views','export','events','color','author','state-title'])
    if (children(root).some(el => !allowed.has(el.localName))) unsupported()
    const local=language(root,locale), rawTitle=local.header('title',80)
    const definition = single(root,'data-containers'), analysis = single(root,'analysis'), input = single(root,'input')
    const buffers = new Map()
    // Unbounded streams in external definitions share the remaining memory budget.
    const declared=children(definition)
    if(declared.length>maxBuffers)budget()
    const sizes=declared.map(el=>num(el,'size',1,0,1e8,true))
    const dynamicCount=sizes.filter(n=>n===0).length
    const remaining=maxCapacity-sizes.reduce((a,b)=>a+b,0)
    const dynamicSize=Math.min(viewLimit,Math.floor(remaining/Math.max(1,dynamicCount)))
    if(remaining<0||dynamicCount&&dynamicSize<1)budget()
    let capacity = 0
    function addBuffer(id,size,init,isStatic) {
      if (buffers.has(id)) fail()
      if (!size) size = dynamicSize
      if ((capacity += size) > maxCapacity || buffers.size >= maxBuffers || size > A.cap || init.length > size) budget()
      buffers.set(id,{size,init,isStatic})
      return id
    }
    for (const container of children(definition)) {
      if (container.localName !== 'container' || attr(container,'type','buffer') !== 'buffer') unsupported()
      const init = attr(container,'init')
      if (init.length > 2097152) budget()
      const values = init ? init.split(',',A.cap+1).map(v=>numeric(v.trim())) : []
      addBuffer(name(container),num(container,'size',1,0,1e8,true),values,bool(container,'static'))
    }
    const ref = id => {
      if (!buffers.has(id)) fail()
      return id
    }
    const sensors = children(input).map(node => parseSensor(node,id =>
      !definition && !analysis && !buffers.has(id) ? addBuffer(id,60000,[],false) : ref(id)))
    if (sensors.length > 12) budget()
    if (!definition && sensors.length === 1 && !sensors[0].columns.length && !analysis && !single(root,'views')) {
      const source = sensors[0].source
      const preset = S.lookup(source === 'audio' ? 'scope' : source)
      if (!preset) unsupported()
      return {spec:{...preset,zh:rawTitle || preset.zh,en:rawTitle || preset.en},xml}
    }
    if (sensors.some(s=>!s.columns.length)) fail()
    if (sensors.reduce((n,s)=>n+s.columns.length,0) > 64) budget()
    const sources = [...new Set(sensors.map(s=>s.source))]
    if (sources.includes('audio') && (sensors.length > 1 || sensors[0].columns.length > 2)) unsupported()
    const modules = children(analysis).map(node=>parseModule(node,ref))
    if (modules.length > 128) budget()
    const param = k => analysis && analysis.hasAttribute(k) ? ref(attr(analysis,k)) : null
    const plan = {sensors,buffers,modules,...parseViews(root,ref,local),sleep:num(analysis,'sleep',0,0,3600),
      dynamic:param('dynamicSleep'),userInput:bool(analysis,'onUserInput'),fill:param('requireFill'),
      minimum:num(analysis,'requireFillThreshold',1,0,A.cap,true),dynamicFill:param('requireFillDynamic')}
    // Static models are evaluated on load or edits. Only a timer or a sensor needs a live session.
    plan.live = Boolean(sensors.length || !plan.userInput && modules.some(node=>node.kind === 'timer'))
    if (!plan.graphs.length) {
      // Data-only definitions get a chart for their first numeric output.
      const cols = sensors[0]?.columns || [], time = cols.find(col=>col.component === 't')
      const series = cols.filter(col=>!['t','rate'].includes(col.component)).map(col => ({
        id:col.id,name:col.id,unit:S.unit(S.lookup(sources[0]) || {unit:''},Math.max(0,col.index-1))
      }))
      if (!series.length) {
        const id = plan.metrics[0]?.id || last(modules)?.outputs[0].id || buffers.keys().next().value
        if (!id) unsupported()
        series.push({id,name:id,unit:''})
      }
      plan.graphs.push({name:rawTitle || series[0].name,x:time?.id || null,xName:time ? 't' : 'n',xUnit:time ? 's' : '',series:series.slice(0,6)})
    }
    const first = plan.graphs[0], title = rawTitle || first.name
    const rate = sources[0] === 'audio' ? sensors[0].rate : Math.max(1,...sensors.map(s=>Math.ceil(s.rate || 200)))
    const timed = bool(analysis,'timedRun')
    const hints = {rate,delay:timed ? num(analysis,'timedRunStartDelay',0,0,120) : 0,
      seconds:timed ? num(analysis,'timedRunStopDelay',0,0,3600) : 0}
    return {spec:{id:'custom',group:'raw',sources,zh:title,en:title,labels:'',unit:first.series[0].unit,
      formula:local.header('description',420),plan,hints},xml}
  }

  function mappedValue(maps,value) {
    return maps.find(m=>value>=m.min && value<=m.max)?.label
  }
  function metricText(metric,value) {
    const match=mappedValue(metric.maps,value)
    if(match!==undefined)return match
    const scaled=value*metric.factor
    if(!S.finite(scaled))return null
    if(metric.scientific)return scaled.toExponential(metric.precision??3)
    return metric.precision===null?scaled:scaled.toFixed(metric.precision)
  }
  class Buffer {
    constructor(definition) {
      this.size = definition.size
      this.fixed = definition.isStatic
      this.ring = new S.Ring(this.size)
      this.append(definition.init)
    }
    get length() { return this.ring.length }
    get current() { return this.length ? this.ring.at(-1) : undefined }
    get values() { return this.ring.tail() }
    clear() { this.ring = new S.Ring(this.size) }
    append(values) {
      for (let i = Math.max(0,values.length-this.size); i < values.length; i++) this.ring.push(values[i])
    }
  }
  class Engine extends S.Engine {
    constructor(spec,opts,zh) {
      super(spec,opts,zh)
      this.plan = spec.plan
      this.columns = new Map()
      this.done = new Set()
      this.graph = 0
      this.cycle = 0
      this.time = 0
      this.clock = {paused:0,origin:null}
      this.stoppedAt = null
      this.ranAt = -Infinity
      this.needsAnalysis = true
      this.fault = null
      this.hadInput = false
      this.states = this.plan.sensors.map(def => ({def,read:0,deadline:0,accum:[],n:0,reset:false}))
      for (const [id,def] of this.plan.buffers) this.columns.set(id,new Buffer(def))
      this.resetControls()
      this.analyze(true)
    }
    resetControls() {
      for (const item of this.plan.controls) {
        const b = this.columns.get(item.id)
        if (!Number.isFinite(b.current)) { b.clear(); b.append([item.value]) }
      }
    }
    control(item) { return this.columns.get(item.id).current }
    shows(item) {
      if(!item.visible)return true
      const v=this.columns.get(item.visible).current
      return Number.isFinite(v)&&v!==0
    }
    caption(button) {
      return button.dynamic?mappedValue(button.maps,this.columns.get(button.dynamic).current)??button.name:button.name
    }
    press(button) {
      if(!this.plan.buttons.includes(button)||!this.shows(button))fail()
      const result=button.writes.map(w=>w.from?this.columns.get(w.from).current:w.value)
      button.writes.forEach((w,i)=>{
        const b=this.columns.get(w.out)
        b.clear()
        if(!w.clear&&result[i]!==undefined)b.append([result[i]])
      })
      this.resetControls()
      this.analyze(true)
    }
    changeControls(settings) {
      if(settings.length!==this.plan.controls.length)fail()
      const writes=new Map()
      this.plan.controls.forEach((item,index)=>{
        const v=settings[index]
        if(v===this.control(item))return
        if(!this.shows(item)||!Number.isFinite(v)||v<item.min||v>item.max||(!item.decimal&&!Number.isInteger(v)))fail()
        if(item.choices.length&&!item.choices.some(option=>option.value===v))fail()
        if(writes.has(item.id)&&writes.get(item.id)!==v)fail()
        writes.set(item.id,v)
      })
      if(!writes.size)return
      const next=id=>writes.get(id)??this.columns.get(id).current
      for(const item of this.plan.controls){
        if(item.edge==='lower'&&next(item.id)>next(item.other))fail()
      }
      for(const [id,value] of writes){
        const b=this.columns.get(id)
        b.clear();b.append([value])
      }
      this.analyze(true)
    }
    measure(source,row) {
      // S.Engine has already validated channel count, time ordering, magnitudes and units.
      this.hadInput = true
      this.time = Math.max(this.time,row[0])
      for (const s of this.states) {
        const def = s.def
        if (source !== def.source) continue
        if (s.reset) {
          for (const col of def.columns) this.columns.get(col.id).clear()
          s.reset = false
        }
        const limit = def.rate && def.strategy !== 'request' && source !== 'audio'
        if (limit && def.average) {
          for (let i = 1; i < row.length; i++) s.accum[i] = (s.accum[i] || 0)+row[i]
          s.n++
        }
        if (limit && row[0]+1e-7 < s.deadline) continue
        let value = row
        if (limit) {
          const step = 1/def.rate
          s.deadline = s.deadline && row[0]-s.deadline < step ? s.deadline+step : row[0]+step
          if (def.average) {
            value = row.map((v,i) => i ? s.accum[i]/s.n : v)
            s.accum = []; s.n = 0
          }
        }
        if (s.read++ % def.stride) continue
        for (const col of def.columns) {
          const v = col.absolute ? Math.hypot(value[1],value[2],value[3]) :
            col.index === -1 ? this.rate : value[col.index]
          this.columns.get(col.id).ring.push(v)
        }
        this.needsAnalysis = true
      }
    }
    analyze(user = false) {
      const p = this.plan
      if (this.fault) throw this.fault
      const wait = this.columns.get(p.dynamic)?.current ?? p.sleep
      if (!user && (!this.needsAnalysis || p.userInput || this.time-this.ranAt+1e-9 < wait)) return
      const min = this.columns.get(p.dynamicFill)?.current ?? p.minimum
      if (p.fill && this.columns.get(p.fill).length < min) return
      this.needsAnalysis = false
      this.ranAt = this.time
      const debit = A.meter()
      try {
        for (const node of p.modules) {
          if (this.done.has(node) || !node.active(this.cycle)) continue
          const outputs = node.outputs.map(o => this.columns.get(o.id))
          const args = node.inputs.map(entry => {
            if (entry.values) return entry.values
            const b = this.columns.get(entry.id)
            debit(b.length)
            return b.values
          })
          const updated = node.compute(args,debit,outputs[0].size,this.time,this.clock)
          for (const entry of node.inputs) {
            const b = this.columns.get(entry.id)
            if (b && !b.fixed && !entry.keep) b.clear()
          }
          updated.forEach((values,i) => {
            if (values === undefined) return
            const buffer = outputs[i]
            debit(values.length)
            if (!node.outputs[i].append) buffer.clear()
            buffer.append(values)
          })
          if (outputs.every(b => b.fixed)) this.done.add(node)
        }
        this.cycle++
        this.resetControls()
        for (const state of this.states) if (state.def.source === 'audio' && !state.def.append) state.reset = true
      } catch (error) { this.fault = error; throw error }
    }
    // Wall-clock time is available only after the user starts a local run.
    // Monotonic pause deltas keep elapsed time independent of clock adjustments.
    resume(seconds,epoch) {
      if (!Number.isFinite(seconds) || !Number.isFinite(epoch)) fail()
      if (this.clock.origin === null) this.clock.origin = epoch
      if (this.stoppedAt !== null) this.clock.paused += Math.max(0,seconds-this.stoppedAt)
      this.stoppedAt = null
    }
    pause(seconds) {
      if (!Number.isFinite(seconds)) fail()
      if (this.clock.origin !== null && this.stoppedAt === null) this.stoppedAt = seconds
    }
    tick(seconds) {
      if (this.plan.sensors.length || this.fault) return
      this.time = Math.max(this.time,seconds)
      this.needsAnalysis = true
    }
    select(index) {
      if (!Number.isInteger(index) || index < 0 || index >= this.plan.graphs.length) fail()
      this.graph = index
    }
    view(limit = viewLimit) {
      if (!Number.isInteger(limit) || limit < 1) fail()
      limit = Math.min(limit,viewLimit)
      this.analyze()
      const g = this.plan.graphs[this.graph], x = this.columns.get(g.x)
      const ys = g.series.map(s => this.columns.get(s.id))
      const n = Math.min(x ? x.length : A.cap,...ys.map(b=>b.length))
      const from = Math.max(0,n-limit)
      const data = {title:S.title(this.spec,this.zh),xName:g.xName,xUnit:g.xUnit,x:[],metrics:[],
        channels:g.series.map(s=>({name:S.safe(s.name,32,'y'),unit:s.unit,style:s.style,values:[]})),rate:this.rate}
      for (let i = from; i < n; i++) {
        const v = x ? x.ring.at(i) : i
        if (!S.finite(v) || !ys.every(b=>S.finite(b.ring.at(i)))) continue
        data.x.push(v)
        ys.forEach((b,j)=>data.channels[j].values.push(b.ring.at(i)))
      }
      for (const metric of this.plan.metrics) {
        if (g.view !== undefined && metric.view !== g.view) continue
        if(!this.shows(metric))continue
        const input=this.columns.get(metric.id).current
        if(!S.finite(input))continue
        const v=metricText(metric,input)
        if(v!==null)data.metrics.push([metric.name,v,mappedValue(metric.maps,input)!==undefined?'':metric.unit])
      }
      data.total = data.x.length+from
      return data
    }
  }

  const escape = value => String(value).replace(/[&<>"']/g,c=>({
    '&':'&amp;', '<':'&lt;', '>':'&gt;', '"':'&quot;', "'":'&apos;'
  })[c])
  // Export a self-contained, read-only set of visible values. No hardware or
  // analysis is requested when this data-only experiment is reopened.
  function chartXml(data) {
    if (!S.valid(data,viewLimit)) fail()
    const lines = ['<?xml version="1.0" encoding="UTF-8"?>','<phyphox version="1.17">',
      '  <title>'+escape(S.safe(data.title,80,'Ink Canvas'))+'</title>',
      '  <category>Ink Canvas</category>','  <data-containers>']
    function column(key,values) {
      lines.push('    <container size="'+values.length+'" init="'+values.join(',')+'" static="true">'+key+'</container>')
    }
    column('x',data.x)
    data.channels.forEach((c,i)=>column('y'+i,c.values))
    lines.push('  </data-containers>','  <views>','    <view label="Data">')
    const xName = escape(S.safe(data.xName,32,'x')), xUnit = escape(S.safe(data.xUnit,16))
    const sameUnits = data.channels.every(c=>c.unit===data.channels[0].unit)
    const groups = sameUnits ? [data.channels] : data.channels.map(c=>[c])
    let index = 0
    for (const group of groups) {
      const yName = escape(group.length > 1 ? 'y' : S.safe(group[0].name,32,'y'))
      lines.push('      <graph label="'+yName+'" labelX="'+xName+'" unitX="'+xUnit+'" labelY="'+yName+'" unitY="'+
        escape(S.safe(group[0].unit,16))+'">','        <input axis="x">x</input>')
      for (const channel of group) lines.push('        <input axis="y" label="'+
        escape(S.safe(channel.name,32,'y'))+'">y'+index+++'</input>')
      lines.push('      </graph>')
    }
    lines.push('    </view>','  </views>','  <export>','    <set name="Data">',
      '      <data name="'+xName+'">x</data>')
    data.channels.forEach((c,i)=>lines.push('      <data name="'+escape(S.safe(c.name,32,'y'))+'">y'+i+'</data>'))
    lines.push('    </set>','  </export>','</phyphox>')
    const xml = lines.join('\n')
    if (new TextEncoder().encode(xml).length > 4194304) throw new Error('size')
    return xml
  }
  return {parse,Engine,cycles,chartXml}
})
