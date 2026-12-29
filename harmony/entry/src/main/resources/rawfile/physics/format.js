// A local .phyphox file is data. No markup is attached to the page, no code is
// evaluated, and reading a file cannot start a sensor, a network request or audio.
(function (host, make) {
  'use strict'
  if (typeof module === 'object' && module.exports) module.exports = make(require('./signals.js'),require('./analysis.js'),require('./plots.js'))
  else host.InkExperiments = make(host.InkSignals,host.InkAnalysis,host.InkPlots)
})(typeof window !== 'undefined' ? window : this, function (S,A,P) {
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
  // Imported output declarations are a description of the experiment,
  // never a command. Check every reference, then retain only the preview
  // mode. Even a timer or an edited parameter cannot start playback.
  function outputPreview(node,ref) {
    if(!node)return ''
    const [sink]=children(node)
    if(children(node).length!==1||node.attributes.length||!['audio','flashlight'].includes(sink.localName))unsupported()
    const audio=sink.localName==='audio'
    if(!children(sink).length||children(sink).length>16)unsupported()
    if(Array.from(sink.attributes).some(a=>!audio||!['rate','normalize','loop'].includes(a.name)))unsupported()
    if(audio){
      num(sink,'rate',48000,1,192000,true)
      bool(sink,'loop');bool(sink,'normalize')
    }
    function parameter(input,names,used){
      const key=attr(input,'parameter'),kind=attr(input,'type','buffer')
      if(input.localName!=='input'||!names.includes(key)||used.has(key)||!['value','buffer'].includes(kind)||
        Array.from(input.attributes).some(a=>!['parameter','type'].includes(a.name)))unsupported()
      used.add(key)
      if(kind==='buffer')ref(name(input))
      else numeric(name(input))
    }
    const light=new Set()
    for(const source of children(sink)){
      if(!audio)parameter(source,['intensity','frequency','dutycycle'],light)
      else if(source.localName==='input')parameter(source,[''],new Set())
      else{
        const tone=source.localName==='tone'
        if(!tone&&source.localName!=='noise'||!children(source).length||
          Array.from(source.attributes).some(a=>!tone||a.name!=='waveform')||
          !['sine','square','sawtooth','triangle'].includes(attr(source,'waveform','sine')))unsupported()
        const keys=tone?['frequency','amplitude','pan','duration']:['amplitude','pan','duration']
        const used=new Set()
        for(const input of children(source))parameter(input,keys,used)
      }
    }
    return sink.localName
  }
  // Render-only history buffers do not have to retain more rows than fit
  // on the local heat map. Analysis buffers keep their strict size limit.
  function historyLimits(root){
    const widths=new Map(),excluded=new Set()
    const views=single(root,'views')
    if(!views)return widths
    for(const axis of root.getElementsByTagName('input')){
      if(axis.children.length)continue
      const el=axis.parentElement
      const id=axis.textContent.trim()
      if(el?.localName==='graph'&&attr(el,'style')==='map'&&el.closest('views')===views){
        const width=num(el,'mapWidth',0,2,4096,true)
        if(!width||widths.has(id)&&widths.get(id)!==width)excluded.add(id)
        else widths.set(id,width)
      }else excluded.add(id)
    }
    for(const id of excluded)widths.delete(id)
    return widths
  }
  const photometry=['t','luma','red','green','blue','hue','saturation','value']
  const exposureKeys=['iso','shutterSpeed','aperture']
  const linearKeys=['linearRed','linearGreen','linearBlue']
  const opticalDetails=[...exposureKeys,...linearKeys,'luminance']
  function opticalSensor(node,spectrum){
    // The native hosts only support the central patch and automatic exposure.
    // Never silently substitute a new area or a manual exposure target.
    const supported=['x1','x2','y1','y2','feature','auto_exposure','aeStrategy']
    // The host controls focus and exposure. An infinity preset is a hint
    // on some spectrometers; we never execute lens commands from a file.
    if(spectrum && attr(node,'locked')==='focus_distance=0')supported.push('locked')
    if(Array.from(node.attributes).some(a=>!supported.includes(a.name))||
      attr(node,'feature')!==(spectrum?'spectroscopy':'photometric')||!bool(node,'auto_exposure',true)||
      !['','avoidOverexposure','prioritizeFramerate'].includes(attr(node,'aeStrategy'))||
      ['x1','y1'].some(key=>num(node,key,null)!==.4)||
      ['x2','y2'].some(key=>num(node,key,null)!==.6))unsupported()
  }
  function opticalDetail(key,detail){
    const read=(k,min,max)=>{
      const n=Object.prototype.hasOwnProperty.call(detail,k)?detail[k]:NaN
      return S.finite(n)&&n>=min&&n<=max?n:NaN
    }
    const iso=read('iso',1,1e8),aperture=read('aperture',.01,1000),shutter=read('shutterSpeed',1e-9,3600)
    if(key==='iso')return iso
    if(key==='aperture')return aperture
    if(key==='shutterSpeed')return shutter
    // Individual pixels have already been linearized by the native sampler.
    // Gamma-encoded patch means cannot recover the mean of linear values.
    const factor=100*aperture**2/(60*iso*shutter)
    const r=read('redLinearMean',0,1),g=read('greenLinearMean',0,1),b=read('blueLinearMean',0,1)
    const value=factor*(key==='luminance'?.2126*r+.7152*g+.0722*b:[r,g,b][linearKeys.indexOf(key)])
    return S.finite(value)?value:NaN
  }
  // Extra readings are bound to the sample that produced them. A missing
  // optional reading must leave a hole, never a zero or an old position.
  function measurementDetail(source,key,detail) {
    if (!detail || typeof detail!=='object' || Array.isArray(detail)) return NaN
    if (source==='camera') return opticalDetail(key,detail)
    if (!Object.prototype.hasOwnProperty.call(detail,key)) return NaN
    const v=detail[key]
    if (!S.finite(v)) return NaN
    if (source==='magnetic') return key==='accuracy' && Number.isInteger(v) && v>=-1 && v<=3 ? v : NaN
    if (source!=='location') return NaN
    switch(key) {
      case 'z': case 'zwgs84': return v
      case 'dir': return v>=0 && v<360 ? v : NaN
      case 'zAccuracy': return v>=0 ? v : NaN
      case 'status': return Number.isInteger(v) && Math.abs(v)<=1 ? v : NaN
      case 'satellites': return Number.isInteger(v) && v>=0 && v<=1024 ? v : NaN
      default: return NaN
    }
  }
  function sensorUnit(source,column) {
    if (source==='bluetooth') return ''
    if (source==='camera') return column.component==='hue'?'°':column.component==='shutterSpeed'?'s':column.component==='luminance'?'a.u.':''
    if (source==='location') return ({lat:'°',lon:'°',dir:'°',z:'m',zwgs84:'m',v:'m/s',accuracy:'m',zAccuracy:'m'})[column.component] || ''
    if (column.detail) return ''
    return S.unit(S.lookup(source) || {unit:''},Math.max(0,column.index-1))
  }
  // ESS is the only supported GATT service. A definition describes a
  // scalar conversion, never a device, a connection policy or a write.
  const gatt = id => '0000'+id+'-0000-1000-8000-00805f9b34fb'
  const characteristics = new Map([
    [gatt('2a6e'),{metric:'temperature',conversion:'int16LittleEndian',scale:100}],
    [gatt('2a6f'),{metric:'humidity',conversion:'uInt16LittleEndian',scale:100}],
    [gatt('2a6d'),{metric:'pressure',conversion:'uInt32LittleEndian',scale:1000}]
  ])
  function parseBluetooth(node,ref) {
    const attrs=(el,allowed)=>Array.from(el.attributes).every(a=>allowed.includes(a.name))
    const outputs=children(node)
    if(!attrs(node,['mode','rate','uuid'])||attr(node,'mode')!=='poll'||num(node,'rate',0)!==1||
      attr(node,'uuid').toLowerCase()!==gatt('181a')||!outputs.length||outputs.length>2)unsupported()
    const reading=characteristics.get(attr(outputs[0],'char').toLowerCase())
    if(!reading)unsupported()
    const columns=outputs.map(el=>{
      if(el.localName!=='output'||characteristics.get(attr(el,'char').toLowerCase())!==reading)unsupported()
      const id=ref(name(el))
      if(attrs(el,['char','extra'])&&attr(el,'extra')==='time')return {id,component:'t',index:0}
      if(!attrs(el,['char','conversion'])||attr(el,'conversion')!==reading.conversion)unsupported()
      // The native bridge reports physical units. XML conversion modules
      // operate on the signed or unsigned *integer* from the characteristic.
      return {id,component:'raw',index:1,rawScale:reading.scale}
    })
    if(columns.filter(col=>col.index===1).length!==1||new Set(columns.map(col=>col.id)).size!==columns.length)unsupported()
    return {source:'bluetooth',bleMetric:reading.metric,columns,rate:1,stride:1,strategy:'request'}
  }
  const physicalSensors = new Set(sensorIds.values())
  function defaultStrategy(root) {
    const version = attr(root,'version','1.0').trim().match(/^(\d+)\.(\d+)(?:\.\d+)?$/)
    if (!version) unsupported()
    return Number(version[1]) > 1 || (Number(version[1]) === 1 && Number(version[2]) >= 14) ? 'auto' : 'limit'
  }
  function parseSensor(node,ref,strategyDefault) {
    if(node.localName==='bluetooth')return parseBluetooth(node,ref)
    const audio = node.localName === 'audio', location = node.localName === 'location'
    const camera=node.localName==='camera',depth=node.localName==='depth'
    if(depth){
      if(attr(node,'mode','closest')!=='average'||
        Array.from(node.attributes).some(a=>!['mode','x1','x2','y1','y2'].includes(a.name))||
        ['x1','y1'].some(k=>num(node,k,.4)!==.4)||['x2','y2'].some(k=>num(node,k,.6)!==.6))unsupported()
    }
    const spectrum=camera&&attr(node,'feature')==='spectroscopy'
    if(camera)opticalSensor(node,spectrum)
    if (!(audio || camera || depth || location || node.localName === 'sensor')) unsupported()
    const source = spectrum ? 'spectroscopy' : depth ? 'depth' : camera ? 'camera' : audio ? 'audio' : location ? 'location' : sensorIds.get(attr(node,'type'))
    if (!source || bool(node,'preferUncalibrated') || node.hasAttribute('nameFilter') || node.hasAttribute('typeFilter')) unsupported()
    const rate = num(node,'rate',audio ? 48000 : 0,0,48000,audio)
    if (audio && ![8000,16000,44100,48000].includes(rate)) unsupported()
    if (!audio && rate > 200) unsupported()
    const strategy = attr(node,'rateStrategy',strategyDefault)
    if (!['auto','request','generate','limit'].includes(strategy)) unsupported()
    const stride = num(node,'stride',1,1,65536,true)
    const available = spectrum ? ['pixelPosition','t'] : depth ? ['t','z'] : camera ? photometry : audio ? ['out','rate'] : location ? ['t','lat','lon','z','v','accuracy'] :
      S.fields[source] ? ['t','x','y','z','abs'] : ['t','x']
    const extras = camera ? opticalDetails : location ? ['z','zwgs84','dir','zAccuracy','status','satellites'] : source==='magnetic' ? ['accuracy'] : []
    const columns = children(node).map(el => {
      if (el.localName !== 'output') unsupported()
      const component = attr(el,'component',depth ? 'z' : audio ? 'out' : location ? 'lat' : 'x')
      if (extras.includes(component)) return {id:ref(name(el)),component,detail:true}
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
    const graphs = [], metrics = [], controls = [], buttons = [], notes = [], picks=[]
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
    const layers=[]
    function transform(el) {
      const inputs=children(el,'input').map(node=>{
        const key=attr(node,'as'),kind=attr(node,'type','buffer')
        if(!['translateX','translateY','rotate','scale','scaleX','scaleY','opacity'].includes(key)||
          !['buffer','value'].includes(kind))unsupported()
        const min=num(node,'min',0),max=num(node,'max',1)
        if(min===max)fail()
        return {key,min,max,mapMin:num(node,'mapMin',0),mapMax:num(node,'mapMax',1),clamp:bool(node,'clamp'),
          id:kind==='buffer'?valueRef(node):null,value:kind==='value'?numeric(name(node)):null}
      })
      if(inputs.length>7||new Set(inputs.map(input=>input.key)).size!==inputs.length)fail()
      return {inputs,ox:num(el,'originX',.5,-4,4),oy:num(el,'originY',.5,-4,4)}
    }
    function drawing(el,kind,view,visible,transforms){
      const dial=kind==='scale',shape=attr(el,'shape',dial?'linear':'rectangle')
      if(!(dial?['linear','circular']:['rectangle','line','circle','arc']).includes(shape))unsupported()
      if(layers.length>=96)budget()
      const inputs=children(el).map(i=>{
        const key=attr(i,'as')
        if(!dial || i.localName!=='input' || !['min','max'].includes(key))unsupported()
        return {key,id:valueRef(i)}
      })
      if(inputs.length>2 || new Set(inputs.map(i=>i.key)).size!==inputs.length)fail()
      const coordinate=(key,def)=>num(el,key,def,-4,4)
      const item={kind,shape,view,inputs,transforms,visible,
        color:attr(el,'color').slice(0,32),lineColor:attr(el,'lineColor').slice(0,32),
        lineWidth:num(el,'lineWidth',dial?.005:.01,0,1),cx:coordinate('centerX',.5),cy:coordinate('centerY',.5),
        startX:coordinate('startX',0),startY:coordinate('startY',.5),endX:coordinate('endX',1),endY:coordinate('endY',.5),
        radius:num(el,'radius',dial?.4:.5,0,4),startAngle:num(el,'startAngle',dial?-2.3562:0,-1000,1000),
        sweepAngle:num(el,'sweepAngle',dial?4.7124:6.2832,-1000,1000)}
      if(!dial) {
        Object.assign(item,{innerRadius:num(el,'innerRadius',0,0,item.radius),cornerRadius:num(el,'cornerRadius',0,0,4),
          left:coordinate('left',0),top:coordinate('top',0),right:coordinate('right',1),bottom:coordinate('bottom',1)})
      } else {
        const directions={north:'N',south:'S',west:'W',east:'E'}
        const label=translated(el,48).replace(/^\[\[direction_short_(north|south|west|east)\]\]$/,(_,d)=>directions[d])
        const orientation=attr(el,'valueOrientation','upright')
        if(!['upright','tangential','radial'].includes(orientation))unsupported()
        Object.assign(item,{min:num(el,'min',0),max:num(el,'max',1),label,unit:unit(attr(el,'unit')),
          size:num(el,'size',1,.05,8),labelX:coordinate('labelPositionX',.5),labelY:coordinate('labelPositionY',.5),
          step:num(el,'ticStep',0,0),tic:coordinate('ticLength',.03),minor:num(el,'minorTics',0,0,32,true),
          minorTic:coordinate('minorTicLength',.015),valueEvery:num(el,'valueEvery',1,0,10000,true),
          precision:num(el,'precision',null,0,8,true),valueDistance:coordinate('valueDistance',.08),orientation})
      }
      layers.push(item)
    }
    function visit(el,group,view,transforms=[]) {
      const kind=el.localName,title=translated(el)
      const visible=el.hasAttribute('visibility')?ref(attr(el,'visibility')):null
      if(['view','group','grid','stack','horizontal','vertical'].includes(kind)){
        for(const child of children(el))visit(child,title||group,view,transforms)
      }else if(kind==='transform'){
        if(transforms.length>=4)budget()
        const nested=transforms.concat(transform(el))
        for(const child of children(el))if(child.localName!=='input')visit(child,group,view,nested)
      }else if(kind==='camera-gui'||kind==='depth-gui'){
        // Viewfinder and the stop control live in native UI. No image or
        // camera command is passed to the drawing engine.
        if(children(el).length)unsupported()
      }else if(kind==='image'){
        const src=attr(el,'src')
        if(!['hue_bar.png','luma_bar.png'].includes(src)||children(el).length||el.attributes.length!==1)unsupported()
        if(layers.length>=96)budget()
        layers.push({kind:'gradient',hue:src==='hue_bar.png',view,inputs:[],transforms,visible})
      }else if(kind==='geometry'||kind==='scale'){
        drawing(el,kind,view,visible,transforms)
      }else if(kind==='graph'){
        const logX=bool(el,'logX'),logY=bool(el,'logY')
        const xUnit=unit(attr(el,'unitX')),yUnit=unit(attr(el,'unitY')),byAxis=new Map()
        if(attr(el,'style')==='map'||children(el,'input').some(axis=>attr(axis,'style')==='map')){
          // A heat map has a single z series and an independent row axis.
          // Only rectangular, three-input maps can be inspected as slices.
          const axes=children(el),width=num(el,'mapWidth',0,2,4096,true)
          if(logX||logY||!width||axes.length!==3||axes.some((axis,i)=>
            axis.localName!=='input'||attr(axis,'axis')!=='xyz'[i]))unsupported()
          const [x,y,z]=axes.map(valueRef)
          const colors=[]
          for(let i=1;i<=32&&el.hasAttribute('mapColor'+i);i++){
            const c=P.mapColor(attr(el,'mapColor'+i))
            if(!c)fail()
            colors.push(c)
          }
          if(el.hasAttribute('mapColor33'))budget()
          if(colors.length===1)unsupported()
          const map={width,y,yName:local.text(attr(el,'labelY'),32)||y,yUnit,logZ:bool(el,'logZ'),
            showScale:bool(el,'showColorScale',true),interpolate:bool(el,'interpolateMapColors',true),colors}
          const zName=local.text(attr(el,'labelZ'),32)||local.text(z,32)
          graphs.push({view,name:title||group||zName,x,xName:local.text(attr(el,'labelX'),32)||x,xUnit,
            map,series:[{id:z,name:zName,unit:unit(attr(el,'unitZ')),style:'lines'}]})
          return
        }
        let x=null
        const targets=children(el,'output')
        if(targets.length){
          if(picks.length||targets.length!==4||!el.hasAttribute('pickLabel')||
            targets.some((axis,i)=>attr(axis,'axis')!==(i%2?'xcal':'x')||Array.from(axis.attributes).some(a=>!['label','axis'].includes(a.name))))unsupported()
          picks.push(...targets.map(valueRef))
        }
        for(const axis of children(el)){
          if(axis.localName==='output')continue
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
          graphs.push({view,logX,logY,name:byAxis.size===1?label:label+' · '+series[0].name,x:id,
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
      const drawing=layers.filter(layer=>layer.view===index)
      if(drawing.length){
        const metric=metrics.slice(start).find(m=>m.unit&&!m.maps.length) || metrics[start]
        const input=drawing.flatMap(d=>d.transforms.flatMap(t=>t.inputs)).find(i=>i.id)
        const id=metric?.id||input?.id
        if(!id)unsupported()
        const title=translated(view)||metric?.name||id
        graphs.push({view:index,name:title,x:null,xName:'n',xUnit:'',drawing,
          series:[{id,name:metric?.name||title,unit:metric?.unit||'',factor:metric?.factor??1}]})
      }
      if(graphs.length===before&&metrics.length>start){
        // No common time axis exists for a dashboard. Use a real buffer as a
        // sample-index plot and keep the other values available as readouts.
        const first=metrics[start]
        graphs.push({view:index,name:translated(view)||first.name,x:null,xName:'n',xUnit:'',
          series:[{id:first.id,name:first.name,unit:first.factor===1?first.unit:''}]})
      }
    }
    if(graphs.length>24||metrics.length>64||controls.length>32||buttons.length>48||notes.length>64)budget()
    return {graphs,metrics,controls,buttons,notes,picks}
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
        ['script','network','audiooutput','iframe'].includes(node.localName.toLowerCase())) unsupported()
      if(['camera','depth','bluetooth'].includes(node.localName.toLowerCase())&&
        (node.parentElement?.localName!=='input'||node.parentElement.parentElement!==root))unsupported()
      if(node.localName.toLowerCase()==='depth-gui'&&(!children(single(root,'input'),'depth').length||
        !node.closest('views')||node.closest('views').parentElement!==root))unsupported()
      if(['image','camera-gui'].includes(node.localName.toLowerCase())){
        if(!children(single(root,'input'),'camera').length||!node.closest('views')||
          node.closest('views').parentElement!==root)unsupported()
      }
      for (const child of children(node)) walk(child,depth+1)
    }
    walk(root,0)
    // Only a root output may describe an optional passive stimulus.
    for(const node of root.getElementsByTagName('*')){
      if(node.localName==='flashlight'&&!(node.parentElement?.localName==='output'&&node.parentElement.parentElement===root))unsupported()
    }
    const allowed = new Set(['title','category','description','icon','link','translations','data-containers','input','output',
      'analysis','views','export','events','color','author','state-title'])
    if (children(root).some(el => !allowed.has(el.localName))) unsupported()
    const local=language(root,locale), rawTitle=local.header('title',80)
    const definition = single(root,'data-containers'), analysis = single(root,'analysis'), input = single(root,'input')
    const buffers = new Map()
    // Unbounded streams in external definitions share the remaining memory budget.
    const history=historyLimits(root)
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
      const width=history.get(id)
      if(width&&size>A.cap&&!isStatic&&!init.length)size=Math.floor(viewLimit/width)*width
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
    const strategyDefault = defaultStrategy(root)
    const sensors = children(input).map(node => parseSensor(node,id =>
      !definition && !analysis && !buffers.has(id) ? addBuffer(id,60000,[],false) : ref(id),strategyDefault))
    const preview=outputPreview(single(root,'output'),ref)
    if(preview&&!definition)unsupported()
    if (sensors.length > 12) budget()
    if(sensors.some(s=>s.source==='bluetooth')&&(sensors.length!==1||single(root,'output')))unsupported()
    if(sensors.some(s=>['depth','camera','spectroscopy'].includes(s.source))&&(sensors.length!==1||sensors[0].columns.length===0))unsupported()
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
    const plan = {sensors,buffers,modules,preview,...parseViews(root,ref,local),sleep:num(analysis,'sleep',0,0,3600),
      dynamic:param('dynamicSleep'),userInput:bool(analysis,'onUserInput'),fill:param('requireFill'),
      minimum:num(analysis,'requireFillThreshold',1,0,A.cap,true),dynamicFill:param('requireFillDynamic')}
    if(sources[0]==='spectroscopy'){
      const cols=sensors[0].columns,components=cols.map(c=>c.component),pos=cols.find(c=>c.component==='pixelPosition')
      if(!pos||new Set(components).size!==cols.length||new Set(cols.map(c=>c.id)).size!==cols.length||
        !components.some(c=>[...linearKeys,'luminance'].includes(c)))unsupported()
      if(cols.some(c=>buffers.get(c.id).isStatic||buffers.get(c.id).init.length||
        (!['t',...exposureKeys].includes(c.component)&&buffers.get(c.id).size<2)))unsupported()
      const writable=new Set([...cols.map(c=>c.id),...plan.controls.map(c=>c.id),
        ...modules.flatMap(m=>m.outputs.map(o=>o.id)),...plan.buttons.flatMap(b=>b.writes.map(w=>w.out))])
      if(new Set(plan.picks).size!==plan.picks.length||plan.picks.some(id=>writable.has(id)||
        buffers.get(id).size!==1||buffers.get(id).init.length||buffers.get(id).isStatic))unsupported()
      if(!plan.graphs.length)unsupported()
      const intensities=cols.filter(c=>[...linearKeys,'luminance'].includes(c.component))
      for(const g of plan.graphs){
        if(g.map||!g.x)unsupported()
        g.spectral=true
        g.wavelength=g.x!==pos.id&&g.xUnit==='nm'
        if(g.x===pos.id)g.xUnit='px'
        for(const line of g.series){
          const c=intensities.find(k=>k.id===line.id)
          if(c){
            const tint=linearKeys.indexOf(c.component)
            if(tint>=0)line.tint=tint
            line.unit='a.u.'
          }
        }
      }
      if(plan.picks.length&&!plan.graphs.some(g=>g.wavelength))unsupported()
    }else if(plan.picks.length)unsupported()
    // Static models are evaluated on load or edits. Only a timer or a sensor needs a live session.
    plan.live = Boolean(sensors.length || !plan.userInput && modules.some(node=>node.kind === 'timer'))
    if (!plan.graphs.length) {
      // Data-only definitions get a chart for their first numeric output.
      const cols = sensors[0]?.columns || [], time = cols.find(col=>col.component === 't')
      const series = cols.filter(col=>!['t','rate'].includes(col.component)).map(col => ({
        id:col.id,name:col.id,unit:sensorUnit(sources[0],col)
      }))
      if (!series.length) {
        const id = plan.metrics[0]?.id || last(modules)?.outputs[0].id || buffers.keys().next().value
        if (!id) unsupported()
        series.push({id,name:id,unit:''})
      }
      plan.graphs.push({name:rawTitle || series[0].name,x:time?.id || null,xName:time ? 't' : 'n',xUnit:time ? 's' : '',series:series.slice(0,6)})
    }
    if(sources[0]==='camera'){
      const columns=sensors[0].columns
      const light=columns.find(col=>col.component==='luma'),time=columns.find(col=>col.component==='t')
      if(light&&time&&columns.some(col=>col.component==='luminance')&&
        !plan.graphs.some(g=>g.series.some(s=>s.id===light.id))&&plan.graphs.length<24){
        // Luma is available on hosts without lens or exposure metadata. Do
        // not label it as calibrated light or substitute it for luminance.
        const name=/^zh/i.test(locale)?'相对亮度 · Luma':'Luma'
        plan.graphs.push({name,x:time.id,xName:'t',xUnit:'s',series:[{id:light.id,name,unit:''}]})
      }
      for(const g of plan.graphs)for(const series of g.series){
        const key=columns.find(col=>col.id===series.id)?.component
        const tint=['red','green','blue'].indexOf(key)
        if(tint>=0)series.tint=tint
      }
      for(const g of plan.graphs)g.needsExposure=g.series.some(s=>
        columns.some(c=>c.id===s.id&&['luminance',...linearKeys].includes(c.component)))
    }
    const first = plan.graphs[0], title = rawTitle || first.name
    const requested = sources.map(source => Math.max(...sensors.filter(s=>s.source===source).map(s=>
      physicalSensors.has(source) && (s.strategy==='generate' || s.strategy==='limit') ? 200 :
        Math.max(1,Math.ceil(s.rate || 200)))))
    const rate = sources[0] === 'spectroscopy' ? 5 : sources[0] === 'depth' ? 30 : sources[0] === 'camera' ? 10 :
      sources[0] === 'audio' ? sensors[0].rate : Math.max(1,...requested)
    if (sources.every(source=>physicalSensors.has(source)) && requested.some(r=>r!==rate)) plan.sourceRates = requested
    const timed = bool(analysis,'timedRun')
    const bleMetric = sensors[0]?.bleMetric
    const hints = {rate,delay:timed && !bleMetric ? num(analysis,'timedRunStartDelay',0,0,120) : 0,
      seconds:timed ? num(analysis,'timedRunStopDelay',0,0,3600) : 0}
    return {spec:{id:'custom',group:'raw',sources,zh:title,en:title,labels:'',unit:first.series[0].unit,
      formula:local.header('description',420),plan,hints,...(bleMetric?{bleMetric}:{})},xml}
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
  // A sampler owns one XML input, even when inputs share a physical sensor.
  // Source timestamps are in seconds. Keep generated readings causal: a sample
  // arriving after a grid point cannot change that point's value or accuracy.
  const eventTolerance = 1e-7
  const maxCatchup = 32
  class Sampler {
    constructor(def) {
      this.def = def
      this.step = physicalSensors.has(def.source) && def.rate > 0 && def.strategy !== 'request' ? 1/def.rate : 0
      this.read = 0
      this.reset = false
      this.restart()
    }
    restart() {
      this.next = null
      this.last = null
      this.detail = null
      this.count = 0
      this.sums = []
      this.autoGrid = false
    }
    accept(row,detail) {
      this.last = row
      this.detail = detail
      if (this.def.average) {
        for (let i=1;i<row.length;i++) this.sums[i] = (this.sums[i] || 0) + row[i]
        this.count++
      }
    }
    emit(engine,time,row,detail) {
      const write = this.read++ % this.def.stride === 0
      if (write && this.count) {
        row = row.map((v,i) => i ? this.sums[i]/this.count : v)
      }
      if (this.count) { this.sums.length = 0; this.count = 0 }
      if (write) engine.writeReading(this.def,time,row,detail)
    }
    sample(engine,row,detail) {
      const t = row[0], step = this.step
      if (!step) return this.emit(engine,t,row,detail)
      // Start a new epoch after a gap. A stalled callback must never allocate
      // seconds or hours of synthetic observations on the WebView thread.
      if (this.next === null || t-this.next >= step*maxCatchup) {
        this.restart()
        this.next = t + step
        this.last = row
        this.detail = detail
        return this.emit(engine,t,row,detail)
      }
      if (this.def.strategy === 'limit') {
        this.accept(row,detail)
        if (t + eventTolerance >= this.next) {
          this.next = t + step
          this.emit(engine,t,row,detail)
        }
        return
      }
      if (this.def.strategy === 'auto') {
        // Use the incoming timestamps while the hardware is near the request.
        // A slow device must not produce duplicate events after a fast burst.
        if (!this.autoGrid) this.autoGrid = (t - this.last[0])*1.1 < step - eventTolerance
        if (!this.autoGrid || t >= this.next + step - eventTolerance) {
          this.restart()
          this.next = t + step
          this.last = row
          this.detail = detail
          return this.emit(engine,t,row,detail)
        }
      }
      for (let i=0;i<maxCatchup && this.next < t - eventTolerance;i++) {
        this.emit(engine,this.next,this.last,this.detail)
        this.next += step
      }
      this.accept(row,detail)
      if (this.next <= t + eventTolerance) {
        this.emit(engine,this.next,row,detail)
        this.next += step
      }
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
      this.lastSpectrum = -1
      this.states = this.plan.sensors.map(def => new Sampler(def))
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
    ingest(source,rows,details){
      // Spectral frames have their own shape and lifetime. They cannot be
      // injected as a scalar reading or reconstructed from patch averages.
      return source==='spectroscopy'?0:super.ingest(source,rows,details)
    }
    spectrum(frame,base=0){
      if(!this.spec.sources.includes('spectroscopy')||!frame||!S.finite(frame.t)||frame.t<0||
        !S.finite(base)||base<0||!S.finite(frame.t+base)||this.lastSpectrum>=frame.t+base)return false
      const {positions:x,redLinear:r,greenLinear:g,blueLinear:b}=frame
      if(!Array.isArray(x)||x.length<2||x.length>256)return false
      if(![r,g,b].every(a=>Array.isArray(a)&&a.length===x.length))return false
      for(let i=0;i<x.length;i++){
        if(!S.finite(x[i])||x[i]<0||x[i]>65535||(i&&x[i]<=x[i-1]))return false
        for(const channel of [r,g,b])if(!S.finite(channel[i])||channel[i]<0||channel[i]>1)return false
      }
      const exposure=exposureKeys.map(k=>opticalDetail(k,frame))
      const factor=100*exposure[2]**2/(60*exposure[0]*exposure[1])
      const normalized=exposure.every(S.finite)&&S.finite(factor)&&factor>0
      const linear=[r,g,b].map(row=>normalized?row.map(v=>v*factor):row)
      const y=x.map((_,i)=>.2126*linear[0][i]+.7152*linear[1][i]+.0722*linear[2][i])
      const clock=base+frame.t
      const values=new Map([['pixelPosition',x],['luminance',y],['t',[clock]],
        ...linearKeys.map((k,i)=>[k,linear[i]]),...exposureKeys.map((k,i)=>[k,[exposure[i]]])])
      const cols=this.plan.sensors[0].columns
      if(cols.some(c=>!values.has(c.component)||values.get(c.component).length>this.columns.get(c.id).size))return false
      // Replace each spectral buffer as a unit. Never mix scans, even if
      // the camera changes resolution or exposure metadata disappears.
      if(this.rawPositions&&(this.rawPositions[0]!==x[0]||last(this.rawPositions)!==last(x)))this.clearCalibration()
      for(const c of cols){
        const buffer=this.columns.get(c.id)
        buffer.clear()
        buffer.append(values.get(c.component))
      }
      this.rawPositions=x.slice()
      this.exposureNormalized=normalized
      this.lastSpectrum=this.time=clock
      this.needsAnalysis=this.hadInput=true
      return true
    }
    clearCalibration(){
      this.calibration=null
      for(const id of this.plan.picks)this.columns.get(id).clear()
      this.needsAnalysis=true
    }
    calibrate(values){
      const x=this.rawPositions
      if(!x||this.plan.picks.length!==4||!Array.isArray(values)||values.length!==4||
        !values.every(S.finite)||Math.abs(values[0]-values[2])<.5||values[1]===values[3]||
        values.some((v,i)=>i%2?v<=0||v>1e6:v<x[0]||v>last(x)))fail()
      this.clearCalibration()
      this.plan.picks.forEach((id,i)=>this.columns.get(id).append([values[i]]))
      this.calibration=values.slice()
      this.analyze(true)
    }
    measure(source,row,buffer,detail) {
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
        s.sample(this,row,detail)
      }
    }
    writeReading(def,time,value,detail) {
      for (const col of def.columns) {
        const v = col.detail ? measurementDetail(def.source,col.component,detail) :
          col.absolute ? Math.hypot(value[1],value[2],value[3]) :
          col.rawScale ? Math.round(value[col.index]*col.rawScale) :
          col.index === -1 ? this.rate : col.index === 0 ? time : value[col.index]
        this.columns.get(col.id).ring.push(v)
      }
      this.needsAnalysis = true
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
      if (this.clock.origin !== null && this.stoppedAt === null) {
        this.stoppedAt = seconds
        for (const state of this.states) state.restart()
      }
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
      if(g.map){
        data.heatmap=P.history(g.map,x,this.columns.get(g.map.y),ys[0],S.finite)
        if(data.heatmap)P.selectRow(data)
      }else for (let i = from; i < n; i++) {
        const v = x ? x.ring.at(i) : i
        if (!S.finite(v) || !ys.every((b,j)=>S.finite(b.ring.at(i)*(g.series[j].factor??1)))) continue
        data.x.push(v)
        ys.forEach((b,j)=>data.channels[j].values.push(b.ring.at(i)*(g.series[j].factor??1)))
      }
      if(g.spectral){
        data.exposureNormalized=!!this.exposureNormalized
        if(g.wavelength&&this.plan.picks.length&&!this.calibration){
          data.needsCalibration=true;data.x=[]
          data.channels.forEach(c=>{c.values=[]})
        }else if(g.wavelength&&data.x.length>1&&data.x[0]>last(data.x)){
          data.x.reverse()
          data.channels.forEach(c=>c.values.reverse())
        }
        if(!this.exposureNormalized)for(const c of data.channels){
          if(c.unit==='a.u.')c.unit=this.zh?'相对值':'relative'
        }
      }
      g.series.forEach((s,i)=>{if(s.tint!==undefined)data.channels[i].tint=s.tint})
      if(g.needsExposure)data.needsExposure=true
      if(g.logX)data.logX=true
      if(g.logY)data.logY=true
      if(g.drawing) data.instrument=P.resolve(g.drawing,id=>this.columns.get(id)?.current)
      for (const metric of this.plan.metrics) {
        if (g.view !== undefined && metric.view !== g.view) continue
        if(!this.shows(metric))continue
        const input=this.columns.get(metric.id).current
        if(!S.finite(input))continue
        const v=metricText(metric,input)
        if(v!==null)data.metrics.push([metric.name,v,mappedValue(metric.maps,input)!==undefined?'':metric.unit])
      }
      data.total = g.map?(data.heatmap?data.heatmap.rows.length*g.map.width:0):data.x.length+from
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
  // An optional native source, exposed only on hosts with camera sampling.
  // The XML is application-owned; no file values are interpolated here.
  function cameraPreset(zh){
    const t=(a,b)=>zh?a:b
    const keys=photometry.concat(['luminance','iso','shutterSpeed','aperture'])
    const graph=(name,unit,series)=>'<graph label="'+name+'" labelX="'+t('时间','Time')+'" unitX="s" labelY="'+
      (series.length===1?name:'')+'" unitY="'+unit+'"><input axis="x">t</input>'+
      series.map(([id,label])=>'<input axis="y" label="'+label+'">'+id+'</input>').join('')+'</graph>'
    const title=t('相机测量','Camera measurements'),light=t('相对亮度','Luma'),hue=t('色相','Hue')
    const xml='<phyphox><title>'+title+'</title><data-containers>'+
      keys.map(k=>'<container size="12000">'+k+'</container>').join('')+
      '</data-containers><input><camera feature="photometric" auto_exposure="true" x1="0.4" x2="0.6" y1="0.4" y2="0.6">'+
      keys.map(k=>'<output component="'+k+'">'+k+'</output>').join('')+
      '</camera></input><views><view label="'+title+'">'+
      graph(light,'',[['luma',light]])+graph('RGB','',[['red',t('红','Red')],['green',t('绿','Green')],['blue',t('蓝','Blue')]])+
      graph(hue,'°',[['hue',hue]])+graph(t('饱和度与明度','Saturation and value'),'',
        [['saturation',t('饱和度','Saturation')],['value',t('明度','Value')]])+
      '</view><view label="'+t('曝光','Exposure')+'">'+
      graph(t('曝光归一亮度','Exposure-normalized luminance'),'a.u.',[['luminance','Y']])+
      '<value label="ISO"><input>iso</input></value><value label="'+t('快门','Shutter')+'" factor="1000" unit="ms">'+
      '<input>shutterSpeed</input></value><value label="'+t('光圈','Aperture')+'"><input>aperture</input></value>'+
      '</view></views></phyphox>'
    const entry=parse(xml).spec
    return {...entry,id:'camera',group:'field',unit:'RGB',zh:'相机测量',en:'Camera measurements'}
  }
  function spectrumPreset(zh){
    const title=zh?'相机光谱':'Camera spectrum',label=zh?'位置':'Position',nm=zh?'波长':'Wavelength'
    const val=zh?'强度':'Intensity',raw=zh?'传感器':'Sensor'
    const pairs=[['px','pixelPosition'],['y','luminance'],['r','linearRed'],['g','linearGreen'],['b','linearBlue']]
    const cal=['p1','nm1','p2','nm2']
    const xml='<phyphox><title>'+title+'</title><data-containers>'+
      [...pairs.map(c=>c[0]),'nm'].map(id=>'<container size="256">'+id+'</container>').join('')+
      cal.map(id=>'<container size="1">'+id+'</container>').join('')+
      '</data-containers><input><camera feature="spectroscopy" auto_exposure="true" x1=".4" y1=".4" x2=".6" y2=".6">'+
      pairs.map(([id,c])=>'<output component="'+c+'">'+id+'</output>').join('')+
      '</camera></input><analysis><formula formula="[3]+([1_]-[2])*([5]-[3])/([4]-[2])">'+
      ['px',...cal].map(id=>'<input keep="true">'+id+'</input>').join('')+
      '<output>nm</output></formula></analysis><views><view label="'+title+'">'+
      '<graph label="'+raw+'" labelX="'+label+'" labelY="'+val+'" pickLabel="Calibrate">'+
      '<input axis="x">px</input><input axis="y">y</input>'+
      cal.map((id,i)=>'<output axis="'+(i%2?'xcal':'x')+'">'+id+'</output>').join('')+
      '</graph><graph label="RGB" labelX="'+label+'"><input axis="x">px</input>'+
      ['r','g','b'].map(id=>'<input axis="y" label="'+id.toUpperCase()+'">'+id+'</input>').join('')+
      '</graph><graph label="'+nm+'" labelX="'+nm+'" unitX="nm" labelY="'+val+'">'+
      '<input axis="x">nm</input><input axis="y">y</input></graph></view></views></phyphox>'
    return {...parse(xml).spec,id:'spectroscopy',group:'field',unit:'px',zh:'相机光谱',en:'Camera spectrum'}
  }
  return {parse,Engine,cycles,chartXml,cameraPreset,spectrumPreset}
})
