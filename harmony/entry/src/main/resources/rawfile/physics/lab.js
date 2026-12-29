(function(){
  'use strict'
  const S=window.InkSignals,P=window.InkPlots,E=window.InkExperiments,F=window.InkFiles,$=name=>document.getElementById(name)
  let awaitingBluetooth=false
  let cameraOption=null,spectrumOption=null,awaitingCamera=false,nativeOptical=false
  const optical=s=>s.sources.some(k=>k==='camera'||k==='spectroscopy')
  const phone=()=>matchMedia('(max-width:760px)').matches
  const shapes={
    spectroscopy:'M3 6h3l2-2h8l2 2h3v14H3zM7 11v4m3-5v6m4-7v8m3-6v4',
    acceleration:'M3 16a9 9 0 1 1 18 0M4 19h16M12 15l5-6m-7 6a2 2 0 1 1 4 0',
    linear:'M3 12h18m-5-5 5 5-5 5M4 8l4 4-4 4',
    gravity:'M12 3v13m-5-5 5 5 5-5M4 20h16',
    gyro:'M4 14a8 4 0 1 0 16 0 8 4 0 1 0-16 0zm8-11v18m-3-15 3-3 3 3',
    rotation:'M5 8a8 8 0 1 1 0 8M5 4v5h5m2 7V8m-3 3 3-3 3 3',
    orientation:'M21 12a9 9 0 1 1-18 0 9 9 0 1 1 18 0zM16 8l-2 6-6 2 2-6z',
    depth:'M3 6h18M3 18h18M12 9v6m-3-3 3 3 3-3',
    proximity:'M3 5v14m18-14v14M6 12h12m-3-3 3 3-3 3M9 9l-3 3 3 3',
    pressure:'M21 12a9 9 0 1 1-18 0 9 9 0 1 1 18 0zm-15 0h1m5-6v1m5 5h1m-6 2 4-5m-6 8h4',
    humidity:'M12 3C10 7 5 11 5 15a7 7 0 1 0 14 0c0-4-5-8-7-12zm-3 11c0 2 1 3 3 4',
    temperature:'M10 14V5a2 2 0 1 1 4 0v9a4 4 0 1 1-4 0zm2 0v4m5-9h2m-2-4h2',
    steps:'M6 13c-1-2-2-5-1-8 2-4 6-2 6 2v4zM7 16l4-1c1 4-3 5-4 1zM14 15V9c1-3 5-3 5 1l-1 6zM14 18l4 1c0 4-5 3-4-1z',
    bluetooth:'M5 6l13 11-6 5V2l6 5L5 18',
    elevator:'M3 3h18v18H3zM9 16V8m-3 3 3-3 3 3m3-3v8m-3-3 3 3 3-3',
    centrifugal:'M3 12a9 5 0 1 0 18 0 9 5 0 1 0-18 0zm9 0 6-9m-4 1 4-1 1 4',
    collision:'M9 12a3.5 3.5 0 1 1-7 0 3.5 3.5 0 1 1 7 0zm13 0a3.5 3.5 0 1 1-7 0 3.5 3.5 0 1 1 7 0zM12 3v3m0 12v3',
    altimeter:'M3 19 11 5l5 9 2-3 4 8H3zM8 10l3 2 3-2',
    sonar:'M3 9v6m4-8a8 8 0 0 1 0 10m4-13a12 12 0 0 1 0 16m10-17v18',
    scope:'M3 5h18v14H3zM5 12h3l2-4 4 8 2-4h3',
    amplitude:'M2 12h3l3-7 4 14 4-14 3 7h3M4 3h16m0 18H4',
    pitch:'M4 20V4m-1 16h18M7 15l4-6 4 2 5-7',
    doppler:'M11 12a4 4 0 1 1-8 0 4 4 0 1 1 8 0zm1-6a8 8 0 0 1 0 12m3-15a12 12 0 0 1 0 18',
    correlation:'M3 7h4l2-4 4 8 3-4h5M3 17h6l2-4 4 8 3-4h3',
    magRuler:'M3 15 15 3l6 6L9 21zM6 12l2 2m1-5 3 3m0-6 2 2',
    tone:'M9 17V6l11-3v12M9 9l11-3M9 18a3 3 0 1 1-6 0 3 3 0 1 1 6 0zm11-2a3 3 0 1 1-6 0 3 3 0 1 1 6 0z',
    camera:'M3 7h4l1.5-2h7L17 7h4v13H3z M16 13a4 4 0 1 1-8 0 4 4 0 0 1 8 0',
    back:'M20 12H4m7-7-7 7 7 7',more:'M5 12h.1M12 12h.1M19 12h.1',
    reset:'M3 4v6h6M3 10a9 9 0 1 1 .9 6',
    folder:'M3 18V5h7l2 3h9v3M3 19l3-8h16l-3 8z',
    search:'M17 10a7 7 0 1 1-14 0 7 7 0 0 1 14 0zm-2 5 6 6',
    sliders:'M3 7h9m4 0h5M3 17h4m4 0h10M16 7a2 2 0 1 1-4 0 2 2 0 1 1 4 0zm-5 10a2 2 0 1 1-4 0 2 2 0 1 1 4 0z',
    close:'M6 6l12 12M6 18 18 6', expand:'M9 4H4v5m11-5h5v5M4 15v5h5m6 0h5v-5',
    fit:'M4 9h5V4m6 0v5h5M4 15h5v5m6 0v-5h5',
    wave:'M2 12h3l3-8 4 16 3-13 3 5h4',data:'M3 20h18M6 16v-4m6 4V4m6 12V8',
    trash:'M3 6h18M9 6V3h6v3M6 6l1 15h10l1-15m-8 4v7m4-7v7',
    share:'M3 15V4h18v11h-5M3 15h5M12 21V10m-4 4 4-4 4 4',
    insert:'M3 18V4h18v9M3 18h9m-5 3 2-3m6 0h7m-3.5-3.5v7',
    play:'M7 4v16l13-8z',pause:'M8 5v14M16 5v14',
    stop:'M6 6h12v12H6z',export:'M12 3v12m-5-5 5 5 5-5M4 16v4h16v-4',
    motion:'M4 5h16M12 5l5 11m3 2a3 3 0 1 1-6 0 3 3 0 1 1 6 0zM4 13c0 3 2 5 5 6',
    sound:'M3 10v4m4-8v12m5-15v18m5-14v10m4-7v4',
    field:'M4 4v10a8 8 0 0 0 16 0V4h-5v10a3 3 0 0 1-6 0V4zM4 9h5m6 0h5',
    raw:'M12 3v10l8 5m-8-5-8 5m8-15-2 3m2-3 2 3M4 18v-3m0 3h3m13 0h-3m3 0v-3',
    clock:'M20 14a8 8 0 1 1-16 0 8 8 0 1 1 16 0zM12 14l3-4M10 2h4m-2 0v3m7 2 2-2',
    tilt:'M3 18h18M3 18 18 5m-5 13a10 10 0 0 0-3-6',
    light:'M16 12a4 4 0 1 1-8 0 4 4 0 1 1 8 0zM12 2v2m0 16v2m10-10h-2M4 12H2m3-7 2 2m10 10 2 2M5 19l2-2M17 7l2-2',
    location:'M12 22s7-8 7-13a7 7 0 0 0-14 0c0 5 7 13 7 13zm2-13a2 2 0 1 1-4 0 2 2 0 1 1 4 0z',
    roll:'M21 12a9 9 0 1 1-3-7l2 2m0-5v5h-5m-3 3v4',
    spring:'M5 3h14m-7 0v3l5 2-10 3 10 3-5 2v2m-3 0h6v4H9z',
    zero:'M3 12h18M12 3v18M18 12a6 6 0 1 1-12 0 6 6 0 1 1 12 0z',
    cloud:'M6 18a4 4 0 0 1 0-8 6 6 0 0 1 12 0 4 4 0 0 1 0 8z'
  }
  let zh=true,dark=false,config={sources:[],features:[]},group='all',engine,spec,data,opts={},custom=null
  let collecting=false,waiting=false,staticData=false,sample=false,sharing=false,pending=false,run=0,seq=0
  let hidden=new Set(),offsets=[],zoom=null,cursor=null,geometry=null,streamTimer=0,alarm=0,notifyTimer=0
  let dirty=false,startTime=0,baseTime=0,shareTime=0,lastActivity=0,cache=null
  const t=pair=>pair.split('|')[zh?0:1],fmt=(n,digits=4)=>S.finite(n)?String(Number(n.toPrecision(digits))):'—'
  const has=feature=>config.features.includes(feature)
  const palette=(i,night)=>night?['#62b7ff','#ff9966','#64dfce','#c8a6ff','#f092b1','#f5cc71'][i]:
    ['#0767b6','#c35414','#00816d','#8052bd','#b43773','#937000'][i]
  const paint=(c,i,night=dark)=>Number.isInteger(c.tint)&&c.tint>=0&&c.tint<=2?
    (night?['#ff8582','#58d493','#7badff']:['#c92737','#088450','#1565cf'])[c.tint]:palette(i,night)
  const groups={all:'全部|All',motion:'运动|Motion',sound:'声学|Sound',field:'环境|Field',raw:'传感器|Sensors'}
  const icon=key=>{
    const ns='http://www.w3.org/2000/svg',svg=document.createElementNS(ns,'svg'),p=document.createElementNS(ns,'path')
    for(const [k,v] of Object.entries({viewBox:'0 0 24 24','aria-hidden':'true',fill:'none',stroke:'currentColor','stroke-width':key==='more'?3.6:1.7,'stroke-linecap':'round','stroke-linejoin':'round'}))svg.setAttribute(k,v)
    p.setAttribute('d',shapes[key]||shapes.wave);svg.appendChild(p);return svg
  }
  const empty=e=>{while(e.firstChild)e.removeChild(e.firstChild)}
  const element=(tag,text='',cls='')=>{const e=document.createElement(tag);e.textContent=text;e.className=cls;return e}
  const action=(i,label,cb)=>{const b=element('button');if(i)b.appendChild(icon(i));b.appendChild(element('span',label));b.onclick=cb;return b}
  const post=message=>{
    if(!window.InkLabHost || !window.InkLabHost.postMessage) return false
    window.InkLabHost.postMessage(JSON.stringify(message));return true
  }
  function notify(message){
    $('notice').textContent=message;$('notice').hidden=false
    clearTimeout(notifyTimer);notifyTimer=setTimeout(()=>$('notice').hidden=true,3400)
  }
  function capable(s){return s.sources.every(source=>config.sources.includes(source))&&(!['tone','sonar'].includes(s.id)||has('tone'))}
  function kind(s){
    if(s.bleMetric)return 'bluetooth'
    const id=s.id==='custom'&&s.sources.length===1?s.sources[0]:s.id
    if(id.endsWith('Clock'))return 'clock'
    if(id.includes('FFT')||id==='spectrum')return 'data'
    if(id==='magnetic')return 'field'
    if(id==='audio')return 'sound'
    return shapes[id]?id:s.group
  }
  function translate(){
    document.documentElement.lang=zh?'zh-Hans':'en'
    document.documentElement.classList.toggle('dark',dark)
    for(const el of document.querySelectorAll('[data-t]')) el.textContent=t(el.dataset.t)
    for(const el of document.querySelectorAll('[data-label]')) {
      const label=t(el.dataset.label);el.setAttribute('aria-label',label);el.title=label
    }
    $('search').placeholder=t('搜索实验或传感器|Search experiments or sensors')
    $('search').setAttribute('aria-label',$('search').placeholder)
    $('open').hidden=!has('import')
    $('share').hidden=!has('lab')&&!has('cloud')
    $('insert').hidden=!has('insert')
  }
  function reportFileError(error){
    const reason=error && error.message
    notify(reason==='unsupported'?t('实验包含尚未支持的模块。未启动采集。|Unsupported experiment module. Capture was not started.'):
      reason==='budget'?t('实验超出本机的计算或容量限制。请减少数据点或简化公式。|This experiment is too large. Reduce the number of samples or simplify the formula.'):
      t('文件格式或数据无效，请检查后重试。|Invalid experiment file or data.'))
  }
  function list(){
    empty($('groups'));empty($('listing'))
    const query=$('search').value.trim().toLowerCase()
    for(const [k,label] of Object.entries(groups)){
      const b=action('',t(label),()=>{group=k;list();$('listing').scrollTop=0})
      b.classList.toggle('active',k===group);b.setAttribute('aria-pressed',String(k===group));$('groups').appendChild(b)
    }
    if(custom&&[custom.spec.en,custom.spec.zh,...custom.spec.sources].join(' ').toLowerCase().includes(query)){
      $('listing').appendChild(element('h3',t('本次导入|Imported')))
      const b=element('button'),glyph=element('i','','glyph')
      glyph.appendChild(icon(kind(custom.spec)));b.appendChild(glyph)
      b.appendChild(element('span',S.title(custom.spec,zh),'title'))
      b.appendChild(element('span',capable(custom.spec)?'XML':t('不可用|N/A'),'meta'))
      b.classList.toggle('active',spec===custom.spec&&!staticData)
      b.onclick=()=>choose(custom.spec,true)
      $('listing').appendChild(b)
    }
    for(const k of ['motion','sound','field','raw']){
      if(group!=='all'&&group!==k)continue
      const rows=S.specs.map(s=>s.id==='camera'&&cameraOption?cameraOption:s).concat(spectrumOption?[spectrumOption]:[])
        .filter(s=>s.group===k && [s.id,s.zh,s.en,s.unit,...s.sources,s.bleMetric?environmentSearch+' '+environmentTitle():''].join(' ').toLowerCase().includes(query))
      if(!rows.length)continue
      $('listing').appendChild(element('h3',t(groups[k])))
      for(const s of rows.sort((a,b)=>Number(capable(b))-Number(capable(a)))){
        const b=element('button'),glyph=element('i','','glyph')
        glyph.appendChild(icon(kind(s)));b.appendChild(glyph)
        const selected=s.bleMetric&&S.environment.includes(spec)?spec:s
        b.appendChild(element('span',s.bleMetric?environmentTitle():S.title(s,zh),'title'))
        b.appendChild(element('span',capable(s)?s.bleMetric?'1 Hz':S.unit(s,0):t('不可用|N/A'),'meta'))
        b.classList.toggle('active',selected===spec && !staticData)
        b.classList.toggle('missing',!capable(s))
        b.onclick=()=>choose(selected,true)
        $('listing').appendChild(b)
      }
    }
    if(!$('listing').childNodes.length)$('listing').appendChild(element('h3',t('没有匹配的实验|No matching experiments')))
  }
  function defaults(s){
    return Object.assign({},S.defaults,{rate:s.sources.includes('audio')?16000:50,delay:0,seconds:0,
      threshold:s.id==='lightClock'?100:s.id==='motionClock'?2:s.id==='proximityClock'?3:0.12},s.hints||{})
  }
  const newEngine=(s,o)=>s.plan?new E.Engine(s,o,zh):new S.Engine(s,o,zh)
  function choose(s,detail){
    if(s===spec&&!staticData&&!analyzed&&engine) {if(detail)document.body.classList.add('detail');return}
    const initial=defaults(s),candidate=newEngine(s,initial)
    empty($('empty-glyph'));$('empty-glyph').appendChild(icon(kind(s)))
    stop(true);spec=s;opts=initial;staticData=false;sample=false;imported=null;analyzed=false
    engine=candidate;resetView()
    if(detail)document.body.classList.add('detail')
    list();render()
  }
  function resetChart(){
    offsets=[];hidden.clear();zoom=null;cursor=null;cache=null;geometry=null
    curveOnly=false;selectedRow=null
    pointers.clear();gesture=null;empty($('series'));data=null
  }
  function resetView(){resetChart();baseTime=0;empty($('graphs'))}
  function calibrateSpectrum(){
    const target=engine
    if(staticData||!target.plan?.picks.length||!target.rawPositions)return
    // Freeze the trace the user is looking at and revoke its live session.
    stop(true);render()
    const p=dialog(t('两点校准|Two-point calibration')),fields=[]
    const x=target.rawPositions,minimum=x[0],maximum=x[x.length-1]
    const point=target.plan.graphs[target.graph].wavelength?null:cursor
    p.appendChild(element('p',t('输入两条已知谱线的传感器列位置和波长。校准仅用于本次实验。|Enter sensor column positions and wavelengths for two known lines. Calibration applies to this session only.')))
    p.appendChild(element('p',fmt(minimum,7)+' – '+fmt(maximum,7)+' px'))
    for(let i=0;i<4;i++){
      const row=element('label','','field'),input=element('input')
      const label=(i%2?t('波长|Wavelength'):t('位置|Position'))+' '+(1+(i>>1))+(i%2?' (nm)':' (px)')
      input.type='number';input.inputMode='decimal';input.step='any'
      input.min=String(i%2?0.0001:minimum);input.max=String(i%2?1e6:maximum)
      input.setAttribute('aria-label',label)
      input.value=String(target.calibration?.[i]??(i===0&&point!=null?x[S.nearest(x,point)]:''))
      row.appendChild(element('span',label));row.appendChild(input);p.appendChild(row)
      fields.push(input)
    }
    const save=action('',t('应用校准|Apply calibration'),()=>{
      if(engine!==target||staticData)return
      const bad=fields.find(field=>field.value===''||!field.checkValidity())
      if(bad){bad.focus();notify(bad.min+' – '+bad.max);return}
      try{
        target.calibrate(fields.map(field=>Number(field.value)))
        clearTimeout(notifyTimer);$('notice').hidden=true
        const index=target.plan.graphs.findIndex(g=>g.wavelength)
        if(index>=0)target.select(index)
        closeDialog();resetChart();render()
      }catch(error){notify(t('请检查两个不同的位置和波长。|Use two distinct positions and wavelengths.'))}
    })
    save.className='primary'
    p.appendChild(save)
    if(target.calibration)p.appendChild(action('reset',t('清除校准|Clear calibration'),()=>{
      if(engine!==target||staticData)return
      target.clearCalibration();target.select(0);closeDialog();resetChart();render()
    }))
  }
  const calibrationCommand={}
  function experimentButtons(){
    const row=$('commands'),plan=!staticData&&spec.plan
    const current=plan?.graphs?.[engine.graph]?.view
    const available=plan?plan.buttons.filter(b=>engine.shows(b)&&b.view===current):[]
    if(plan?.picks?.length&&engine.rawPositions)available.unshift(calibrationCommand)
    row.hidden=available.length===0
    while(row.childElementCount>available.length)row.lastElementChild.remove()
    available.forEach((item,i)=>{
      let button=row.children[i]
      if(!button){button=element('button');row.appendChild(button)}
      if(item===calibrationCommand){
        showText(button,t('两点校准|Calibrate'))
        button.title=button.textContent
        button.action=item
        button.onclick=calibrateSpectrum
        return
      }
      showText(button,engine.caption(item))
      button.title=button.textContent
      if(button.action===item)return
      button.action=item
      button.onclick=()=>{
        if(staticData||spec.plan!==plan||!engine.shows(item))return
        try{
          engine.press(item)
          cursor=null;zoom=null;render()
        }catch(error){
          stop(true);reportFileError(error)
        }
      }
    })
  }
  const environmentTitle=()=>t('蓝牙环境传感器|Bluetooth environment')
  const environmentSearch=S.environment.map(s=>[s.zh,s.en,s.bleMetric,s.unit].join(' ')).join(' ')
  function pickEnvironment(s){
    if(s===spec||waiting||collecting||staticData||analyzed||spec.plan)return
    if(!data.x.length){choose(s,true);return}
    const current=spec
    const p=dialog(t('切换测量项目？|Switch measurement?'))
    p.appendChild(element('p',t('切换会清空当前曲线。需要保留时，请先导出数据或插入白板。|This clears the current graph. Export it or insert it into the board to keep a copy.')))
    const change=action('reset',t('切换到|Switch to ')+S.title(S.lookup(s.bleMetric),zh),()=>{
      closeDialog()
      if(!collecting&&!waiting&&!staticData&&!analyzed&&current===spec)choose(s,true)
    })
    change.className='primary';p.appendChild(change)
    p.appendChild(action('',t('取消|Cancel'),closeDialog))
  }
  function environmentButtons(row){
    row.hidden=false
    row.setAttribute('aria-label',t('蓝牙测量项目|Bluetooth measurement'))
    if(!row.children.length)for(const sensor of S.environment){
      const b=action('', '',()=>pickEnvironment(sensor))
      row.appendChild(b)
    }
    S.environment.forEach((sensor,index)=>{
      const button=row.children[index],metric=S.lookup(sensor.bleMetric)
      const label=zh?metric.zh:metric.id==='humidity'?'Humidity':metric.en
      button.firstChild.textContent=label
      button.setAttribute('aria-label',S.title(metric,zh)+' · '+sensor.unit)
      button.setAttribute('aria-pressed',String(spec===sensor))
      button.disabled=waiting||collecting
    })
  }
  function graphOptions(){
    const row=$('graphs'),plan=!staticData&&spec.plan
    const environmental=!staticData&&!analyzed&&S.environment.includes(spec)
    row.classList.toggle('environment',environmental)
    if(environmental){environmentButtons(row);return}
    row.setAttribute('aria-label',t(row.dataset.label))
    row.hidden=!plan||plan.graphs.length<2
    if(row.hidden){empty(row);return}
    if(!row.children.length)plan.graphs.forEach((g,index)=>{
      const b=action('',g.name,()=>{
        if(engine.graph===index)return
        stopShare();engine.select(index);resetChart();render()
      })
      b.title=g.name
      row.appendChild(b)
    })
    Array.from(row.children).forEach((el,i)=>el.setAttribute('aria-pressed',String(engine.graph===i)))
  }
  // Keep local files separate from the WebView's remote and example data.
  // Work is committed only after a complete pass. Closing the panel, leaving
  // the app or receiving a new document invalidates any pending pass.
  let imported=null,analyzed=false,pass=0,processing=false
  function inspectFile(){
    if(!staticData||!imported||!F.recordingType(spec))return
    const p=dialog(t('分析本地记录|Analyse recording'))
    const sources=F.recordingSources(spec)
    const raw=source=>S.lookup(source==='audio'?'scope':source)
    p.appendChild(element('strong',S.title(spec,zh)))
    let input
    try{input=F.recording(spec,imported)}catch(_){
      const columns=sources.map(source=>{
        const unit=source==='audio'?t('归一化振幅|normalised amplitude'):S.unit(raw(source),0)
        if(sources.length>1)return F.recordingColumns(source).map(name=>name+' ['+unit+']').join(', ')
        const names=S.fields[source]===3?'X, Y, Z':S.title(raw(source),zh)
        return names+' ['+unit+']'
      })
      p.appendChild(element('p',t('所需数据|Expected data')+' · t [s], '+columns.join(', ')))
      if(sources.length>1)p.appendChild(element('p',t('各传感器共用第一列时间。请保留列名中的传感器名称与轴向。|Use one time column for all sensors. Keep the sensor and axis names in each heading.')))
      p.appendChild(element('p',t('请核对时间顺序、采样范围和单位。时间须严格递增，支持 2 至 60,000 点。|Check the units, range and time order. Use 2 to 60,000 samples with increasing timestamps.')))
      if(sources[0]==='audio')p.appendChild(element('p',t('声音样本范围为 −1 到 1，须等间隔采样。|Audio samples must be equally spaced and between −1 and 1.')))
      return
    }
    p.appendChild(element('p',sources.map(source=>S.title(raw(source),zh)).join(' + ')+' · '+input.columns.join(' / ')))
    p.appendChild(element('p',input.n+t(' 点 · | samples · ')+fmt(input.duration,6)+' s · '+fmt(input.rate,6)+' Hz'))
    p.appendChild(element('p',t('将使用文件里的全部原始数据，不启用传感器。|Uses the whole original recording. Sensors stay off.')))
    const start=action('data',t('开始分析|Analyse'),()=>analyzeFile(input,opts))
    start.classList.add('primary')
    p.appendChild(start)
  }
  function analyzeFile(input,candidate,settings){
    if(!imported||(!staticData&&!analyzed))return
    stop(true)
    const p=dialog(t('正在分析|Analysing')),progress=element('p')
    progress.setAttribute('role','status');p.appendChild(progress)
    p.appendChild(action('close',t('取消|Cancel'),closeDialog))
    processing=true
    const id=++pass,params=settings??spec.plan?.controls.map(c=>engine.control(c))
    let next,index=0,work=0
    const useAudio=input.source==='audio',chunk=useAudio?2048:Math.max(16,Math.ceil(input.n/320))
    function step(){
      if(pass!==id)return
      const start=performance.now()
      try{
        if(!next){
          next=newEngine(spec,candidate)
          if(params)next.changeControls(params)
          if(spec.plan)next.select(engine.graph)
        }
        do{
          const end=Math.min(input.n,index+chunk)
          if(input.feed(next,index,end)!==end-index)throw Error('invalid')
          index=end
          if(spec.plan)next.analyze()
        }while(index<input.n&&performance.now()-start<8)
        work+=performance.now()-start
        if(work>4500)throw Error('budget')
        if(index<input.n){
          progress.textContent=index+' / '+input.n
          setTimeout(step,0)
          return
        }
        next.view()
        engine=next;opts=candidate;sample=false;staticData=false;analyzed=true
        closeDialog();resetView();list();render()
      }catch(error){
        closeDialog();reportFileError(error)
      }
    }
    setTimeout(step,0)
  }
  function openData(source,isSample=false,fromFile=false){
    const checked=F.validate(source)
    stop(true);resetView();staticData=true;sample=isSample;data=checked
    imported=fromFile?checked:null;analyzed=false
    document.body.classList.add('detail');list();render()
  }
  function example(){
    const x=Array.from({length:801},(_,i)=>i/80)
    const y=x.map(t=>Math.sin(2*Math.PI*t/1.42)*Math.exp(-0.052*t))
    openData({title:t('示例 · 阻尼振动|Sample · Damped oscillation'),xName:t('时间|Time'),xUnit:'s',x,
      channels:[{name:t('位移|Displacement'),unit:'cm',values:y.map(v=>3.2*v)}]},true)
  }
  function closeDialog(){pass++;processing=false;$('veil').hidden=true;empty($('panel'))}
  function dialog(title) {
    if(processing)closeDialog()
    $('dialog-title').textContent=title;$('veil').hidden=false
    empty($('panel'));$('dismiss').focus();return $('panel')
  }
  function showOptions(){
    const p=dialog(t('实验参数|Experiment settings')),values={}
    function field(label,key,min,max,step,menu){
      const e=element('label','','field'),input=element(menu?'select':'input')
      e.appendChild(element('span',t(label)))
      if(menu){
        for(const [v,l] of menu){const o=element('option',l);o.value=String(v);input.appendChild(o)}
      }else{input.type='number';input.step=String(step);input.min=String(min);input.max=String(max);input.inputMode='decimal'}
      input.value=opts[key];e.appendChild(input);p.appendChild(e);values[key]=[input,min,max]
    }
    if(spec.formula)p.appendChild(element('p',spec.formula))
    const id=spec.id,audio=spec.sources.includes('audio'),plan=spec.plan
    const customInputs=[]
    if(spec.bleMetric&&!analyzed){
      p.appendChild(element('p',environmentTitle()+' · '+S.title(S.lookup(spec.bleMetric),zh)+' · 1 Hz'))
      p.appendChild(element('p',t('每次开始时选择已配对的设备。暂停或离开实验后自动断开。|Choose a paired device each time you start. Pausing or leaving the experiment disconnects it.')))
    }
    if(plan) {
      const names=spec.sources.map(source=>source==='spectroscopy'?t('相机光谱|Camera spectrum'):source==='camera'?t('相机|Camera'):S.title(S.lookup(source==='audio'?'scope':source),zh))
      if(!spec.bleMetric&&names.length)p.appendChild(element('p',t('数据源|Sources')+' · '+names.join(' / ')+' · '+opts.rate+' Hz'))
      if(spec.sources.includes('spectroscopy'))p.appendChild(element('p',t('使用取景框中央各列的线性颜色均值。对焦和曝光由设备控制，文件中的镜头设置不生效。缺少曝光信息时显示相对强度。|Uses mean linear colours by column in the centre. The device controls focus and exposure. Lens settings from the file are ignored. Without exposure data, intensities are relative.')))
      if(spec.sources.includes('camera'))p.appendChild(element('p',t('自动曝光，每秒最多 10 次。只读取画面中心区域的色彩和亮度数值。相对亮度不能用作照度计读数。|Auto exposure, up to 10 samples/s. Only colour and brightness readings from the centre area are returned. Luma is not an illuminance measurement.')))
      if(plan.preview)p.appendChild(element('p',plan.preview==='audio'?
        t('仅分析数据和预览参数，不播放文件中的声音。|Analysis and parameter preview only. Sound from the file is disabled.'):
        t('仅计算参数，不会开启闪光灯。|Parameter preview only. The flashlight stays off.')))
      plan.notes.forEach(note=>p.appendChild(element('p',note)))
      plan.controls.forEach((control,i)=>{
        if(!engine.shows(control))return
        const row=element('label','','field'),input=element(control.choices.length?'select':'input')
        const hint=control.edge==='lower'?t('下限|Lower'):control.edge==='upper'?t('上限|Upper'):''
        const label=control.name+(hint?' · '+hint:'')+(control.unit?' ('+control.unit+')':'')
        const caption=element('span',label),value=engine.control(control)
        row.appendChild(caption)
        if(control.choices.length){
          for(const choice of control.choices){
            const item=element('option',choice.label)
            item.value=String(choice.value);input.appendChild(item)
          }
          input.value=String(value)
        }else if(control.toggle){
          input.type='checkbox';input.checked=!!value
        }else if(control.kind==='slider'){
          input.type='range';input.min=String(control.min);input.max=String(control.max)
          input.step=control.step?String(control.step):'any';input.value=String(value)
          row.classList.add('range')
          const current=element('output',fmt(value,6))
          input.oninput=()=>showText(current,fmt(Number(input.value),6))
          row.appendChild(current)
        }else{
          input.type='number';input.inputMode='decimal';input.step=control.decimal?'any':'1'
          input.min=String(control.min*control.factor);input.max=String(control.max*control.factor)
          input.value=String(value*control.factor)
        }
        input.setAttribute('aria-label',label)
        row.appendChild(input);p.appendChild(row)
        customInputs.push([input,control,i,control.toggle?input.checked:input.value])
      })
      if(plan.live&&!analyzed){
        if(!spec.bleMetric)field('延迟开始 (s)|Delay (s)','delay',0,120,0.1)
        field('定时停止 (s) · 0 关闭|Stop after (s) · 0 off','seconds',0,3600,0.1)
      }
    }else if(spec.bleMetric&&!analyzed){
      field('定时停止 (s) · 0 关闭|Stop after (s) · 0 off','seconds',0,3600,1)
    }else if(id!=='tone'&&!analyzed){
      field('采样率 (Hz)|Sample rate (Hz)','rate',1,48000,1,(audio?[8000,16000,44100,48000]:[1,5,10,20,50,100,200]).map(v=>[v,v]))
      field('延迟开始 (s)|Delay (s)','delay',0,120,1);field('定时停止 (s) · 0 关闭|Stop after (s) · 0 off','seconds',0,3600,1)
      if(!audio)field('低通系数 · 1 关闭|Low pass · 1 off','filter',0.01,1,0.01)
    }
    if(['pendulum','spring','roll'].includes(id))field('测量轴|Axis','axis',-1,2,1,[[-1,t('自动|Auto')],[0,'X'],[1,'Y'],[2,'Z']])
    if(id==='pendulum')field('摆长 (m)|Length (m)','length',0.001,100,0.001)
    if(id==='spring')field('质量 (kg)|Mass (kg)','mass',0.001,100,0.001)
    if(id==='roll'||id==='magRuler')field('参考距离或半径 (m)|Reference radius (m)','radius',0.0001,100,0.0001)
    if(id==='magRuler'){field('参考场强 (µT)|Reference field (µT)','reference',0.01,100000,0.01);field('背景场 (µT)|Background (µT)','magneticOffset',0,100000,0.01)}
    if(id==='altimeter')field('海平面气压 (hPa)|Sea-level pressure (hPa)','pressure',100,2000,0.01)
    if(id.endsWith('Clock')||id==='collision'){field('触发阈值|Threshold','threshold',0.0001,audio?1:100000,0.01);field('最短间隔 (s)|Minimum interval (s)','debounce',0.001,60,0.01)}
    if(id==='doppler'||id==='tone')field('基准频率 (Hz)|Reference (Hz)','baseFrequency',20,id==='tone'?6000:16000,1)
    if(id==='doppler'||id==='sonar')field('声速 (m/s)|Sound speed (m/s)','soundSpeed',100,2000,1)
    if(id==='tone'){field('结束频率 (Hz)|End frequency (Hz)','endFrequency',20,6000,1);field('时长 (s)|Duration (s)','duration',0.05,8,0.05);field('振幅|Amplitude','amplitude',0.01,0.15,0.01)}
    if(['pitch','doppler','spectrum','correlation','magFFT','accFFT'].includes(id))
      field('变换长度|FFT length','fft',128,16384,1,[128,256,512,1024,2048,4096,8192,16384].map(x=>[x,x]))
    if(analyzed)p.appendChild(element('p',t('应用后将使用原始文件重新计算。|Changes recalculate the original recording.')))
    else if(!plan && data && data.x.length && id!=='tone')p.appendChild(element('p',t('应用新参数将清空本次采集。|Applying new settings clears this run.')))
    const apply=action('',t('应用|Apply'),()=>{
      const candidate=Object.assign({},opts)
      for(const [key,[input,min,max]] of Object.entries(values)){
        const value=Number(input.value)
        if(!input.value || !Number.isFinite(value)||value<min||value>max){input.focus();notify(min+' – '+max);return}
        candidate[key]=value
      }
      if(plan){
        const entries=plan.controls.map(control=>engine.control(control))
        for(const [el,c,index,initial] of customInputs){
          if(initial===(c.toggle?el.checked:el.value))continue
          const value=c.toggle?Number(el.checked):c.kind==='edit'?Number(el.value)/c.factor:Number(el.value)
          if(!c.toggle&&(!el.value||!Number.isFinite(value)||value<c.min||value>c.max||(!c.decimal&&!Number.isInteger(value)))){
            el.focus();notify(t('请检查输入值|Check the value')+' · '+c.name);return
          }
          entries[index]=value
        }
        try{
          if(analyzed){
            analyzeFile(F.recording(spec,imported),candidate,entries);return
          }
          if(entries.some((v,i)=>v!==engine.control(plan.controls[i]))){
            stopShare();engine.changeControls(entries);resetChart()
          }
          opts=candidate;engine.opts=Object.assign({},opts)
          closeDialog();render()
        }catch(error){reportFileError(error)}
        return
      }
      if(analyzed){
        try{analyzeFile(F.recording(spec,imported),candidate)}catch(error){reportFileError(error)}
        return
      }
      if(id==='sonar')candidate.rate=Math.max(16000,candidate.rate)
      if(JSON.stringify(candidate)!==JSON.stringify(opts)){opts=candidate;clearData()}
      closeDialog()
    })
    apply.classList.add('primary');p.appendChild(apply)
  }

  function currentBin(){
    const row=data.heatmap.rows[data.row]
    return cursor===null?Math.max(0,row.peak):S.nearest(row.x,cursor)
  }
  function pickCell(r,k){
    const row=P.selectRow(data,r)
    selectedRow=row.id
    cursor=row.x[S.clamp(k,0,row.x.length-1)]
    drawView()
  }
  function resetPlot(){
    selectedRow=null;zoom=null;cursor=null
    if(data?.heatmap)P.selectRow(data)
    drawView()
  }
  function mapDetails(){
    const {heatmap:m,row,x,xName,xUnit,channels}=data,i=currentBin(),z=channels[0]
    return [[m.yName,m.rows[row].y,m.yUnit],[xName,x[i],xUnit],[z.name,z.values[i],z.unit]]
  }
  function mapMode(){
    const button=$('slice'),active=!!data?.heatmap
    button.hidden=!active
    if(!active)return
    const m=data.heatmap
    if(selectedRow!==null){
      const r=m.rows.findIndex(row=>row.id===selectedRow)
      if(r!==-1)P.selectRow(data,r)
      else{selectedRow=null;zoom=null;cursor=null}
    }
    showText(button,curveOnly?t('返回热图|Heat map'):t('查看曲线|View slice'))
    button.title=t('只插入或共享选中行的曲线|Only the selected row is inserted or shared')
  }
  function visible(all=false) {
    if(!data || !data.x.length) return null
    if(zoom && (zoom[0]>=data.x.length || zoom[1]>data.x.length)) zoom=null
    const [lo,hi]=(!all&&zoom)?zoom:[0,data.x.length]
    const shown=Object.assign({},data,{x:data.x.slice(lo,hi),channels:[]})
    data.channels.forEach((c,i)=>{
      if(hidden.has(i))return
      const offset=offsets[i]||0,values=c.values.slice(lo,hi)
      shown.channels.push({index:i,name:c.name,style:c.style,unit:c.unit,values:offset?values.map(v=>v-offset):values,color:paint(c,i),tint:c.tint})
    })
    if(data.heatmap){
      const m=data.heatmap
      // Local 2D data never crosses the chart v1 bridge. Use the chosen row
      // for statistics, the printable chart, CSV and the live presentation.
      shown.asMap=!curveOnly
      const stamp=fmt(m.rows[data.row].y,6)+(m.yUnit?' '+m.yUnit:'')
      shown.stamp=stamp
      shown.title=S.safe(data.title,50,'Lab')+' · '+stamp
    }
    return shown.channels.length?P.logSamples(shown):null
  }
  function wire(running=collecting){
    const view=visible()
    if(view?.heatmap){
      // The approved title must stay stable until the presentation ends.
      // Indicate the currently selected scan on its one-dimensional series.
      view.title=S.safe(data.title,80,'Lab')
      const channel=view.channels[0]
      channel.name=S.safe(channel.name,Math.max(1,29-view.stamp.length),'z')+' · '+view.stamp
    }
    return S.frame(view,++seq,running)
  }
  function draw(canvas,view,print=false){
    const w=print?1200:canvas.clientWidth,h=print?720:canvas.clientHeight
    if(!print)geometry=null
    if(!w||!h)return
    const ratio=print?1:Math.min(2,window.devicePixelRatio||1)
    if(canvas.width!==Math.floor(w*ratio))canvas.width=Math.floor(w*ratio)
    if(canvas.height!==Math.floor(h*ratio))canvas.height=Math.floor(h*ratio)
    const g=canvas.getContext('2d')
    if(!g)return
    g.setTransform(ratio,0,0,ratio,0,0);g.clearRect(0,0,w,h)
    if(!view || !view.x.length)return
    const black=dark&&!print,ink=black?'#edf3ff':'#172234',muted=black?'#b9c8d9':'#53677b',grid=black?'#364252':'#e1e8ef'
    const font=(n,strong=false)=>(strong?'600 ':'')+n+'px "Segoe UI", "HarmonyOS Sans", sans-serif'
    if(print){
      g.fillStyle='#fff';g.fillRect(0,0,w,h);g.fillStyle=ink;g.font=font(32,true)
      g.fillText(view.title,48,56,w-96);g.font=font(19)
      const step=Math.min(255,(w-96)/view.channels.length)
      view.channels.forEach((c,i)=>{
        g.fillStyle=paint(c,i,false);g.fillRect(48+step*i,84,22,5)
        g.fillStyle=ink;g.fillText(c.name+(c.unit?' · '+c.unit:''),80+step*i,94,step-42)
      })
    }
    if(view.instrument){
      const margin=print?118:0
      P.instrument(g,view.instrument,0,margin,w,h-margin,ink)
      return
    }
    const left=print?108:w<400?51:68,top=print?145:28,right=w-(print?48:21),bottom=h-(print?72:39)
    if(right<=left||bottom<=top)return
    if(view.asMap&&!print){
      const mapTop=view.heatmap.showScale&&h>=170?52:top
      if(!Number.isFinite(view.heatmap.min)){
        g.textAlign='center';g.font=font(13);g.fillStyle=muted
        g.fillText(t('对数色标需要正数|Log scale needs positive samples'),w/2,h/2,w-20)
        return
      }
      geometry={left,right,top:mapTop,bottom,heat:true}
      P.heatmap(g,view,geometry,currentBin(),{muted,grid,fmt,font:font(w<400?10:12)})
      return
    }
    const {x,channels}=P.project(view)
    const xrange=S.stats(x)
    let xmin=xrange.min,xmax=xrange.max
    if(xmax===xmin){xmin-=0.5;xmax+=0.5}
    const tx=v=>left+(v-xmin)*(right-left)/(xmax-xmin)
    const line=(a,b,c,d,color,width=1)=>{g.beginPath();g.moveTo(a,b);g.lineTo(c,d);g.lineWidth=width;g.strokeStyle=color;g.stroke()}
    const labelSize=print?18:w<400?10:12
    const nx=Math.max(2,Math.min(10,Math.floor((right-left)/(print?126:78))))
    const axisTicks=(a,b,n,log)=>log?P.logarithmicTicks(S.ticks(a,b,n)):S.ticks(a,b,n)
    const xticks=axisTicks(xmin,xmax,nx,view.logX)
    const lanes=S.scales(channels,top,bottom,print?36:26)
    const idx=S.indices({x,channels},Math.max(128,Math.round((right-left)*2)))
    const near=print||cursor===null?null:S.nearest(x,view.logX?Math.log10(cursor):cursor)
    if(!print)geometry={left,right,xmin,xmax,logX:view.logX,axisX:x,rawX:view.x}
    g.font=font(labelSize);g.textBaseline='middle'
    for(const lane of lanes) {
      const {min,max,y,indices}=lane
      const height=lane.bottom-lane.top
      const ny=Math.min(8,Math.round(height/(print?51:36)))
      const yticks=axisTicks(min,max,ny,view.logY)
      g.fillStyle=muted;g.textAlign='right'
      // In very short lanes only draw a centre tick. Never overlap neighboring labels.
      const compact=height<labelSize*3
      const middle=yticks[Math.floor(yticks.length/2)]
      for(const tick of yticks) {
        const py=y(tick.value)
        if(tick.value===0)line(left,py,right,py,muted,.85)
        else line(left,py,right,py,grid)
        if(height>labelSize*1.7&&(!compact||tick===middle))g.fillText(tick.label,left-9,py,left-12)
      }
      for(const tick of xticks) {
        const px=tx(tick.value)
        line(px,lane.top,px,lane.bottom,grid)
      }
      const label=lanes.length===1?lane.unit:
        indices.map(i=>channels[i].name).join(' / ')+(lane.unit?' · '+lane.unit:'')
      const lineColor=k=>print?paint(channels[k],k,false):channels[k].color
      g.fillStyle=indices.length===1?lineColor(indices[0]):muted
      if(lanes.length===1||lane.gap>=labelSize+3) {
        g.textAlign='left'
        g.fillText((view.logY?'log ':'')+label,left,lane.top-(print?19:labelSize),right-left)
      }else if(height>labelSize*2.8||height<=labelSize*1.7){
        g.textAlign='right';g.fillText(lane.unit||channels[indices[0]].name,left-9,(lane.top+lane.bottom)/2,left-12)
      }
      g.save();g.beginPath();g.rect(left-2,lane.top-2,right-left+4,height+4);g.clip()
      if(view.markers)for(const raw of view.markers){
        const t=view.logX?Math.log10(raw):raw
        if(t>=xmin&&t<=xmax)line(tx(t),lane.top,tx(t),lane.bottom,'#e38c46',1)
      }
      if(near!==null)line(tx(x[near]),lane.top,tx(x[near]),lane.bottom,muted,1)
      for(const k of indices) {
        const c=channels[k],color=lineColor(k)
        g.beginPath();g.lineWidth=print?3.5:1.9;g.strokeStyle=color;g.lineJoin='round';g.lineCap='round'
        if(c.style==='dots'){
          g.fillStyle=color
          for(const i of idx){
            g.moveTo(tx(x[i])+3,y(c.values[i]))
            g.arc(tx(x[i]),y(c.values[i]),print?4:2.5,0,Math.PI*2)
          }
          g.fill()
        }else{
          if(c.style==='vbars'){
            const base=view.logY?lane.bottom:S.clamp(y(0),lane.top,lane.bottom)
            g.lineWidth=S.clamp((right-left)*.72/idx.length,print?2:1,print?18:9)
            for(const i of idx){g.moveTo(tx(x[i]),base);g.lineTo(tx(x[i]),y(c.values[i]))}
          }else{
            let previous=-1
            for(const i of idx){
              const px=tx(x[i]),py=y(c.values[i])
              if(previous<0||view.blocks&&view.blocks[i]!==view.blocks[previous]){
                g.moveTo(px,py)
                if(view.blocks)g.lineTo(px,py)
              }else g.lineTo(px,py)
              previous=i
            }
          }
          g.stroke()
        }
        if(x.length===1||near!==null) {
          const j=near??0
          g.fillStyle=color;g.beginPath();g.arc(tx(x[j]),y(c.values[j]),print?5:3.5,0,Math.PI*2);g.fill()
        }
      }
      g.restore()
    }
    g.fillStyle=muted
    for(const tick of xticks){
      const px=tx(tick.value)
      g.textAlign=px>right-22?'right':px<left+22?'left':'center'
      g.fillText(tick.label,px,bottom+(print?21:13),(right-left)/xticks.length*.95)
    }
    g.textAlign='center';g.fillText((view.logX?'log ':'')+view.xName+(view.xUnit?' ('+view.xUnit+')':''),(left+right)/2,h-(print?21:9),right-left)
    if(near!==null) {
      const x0=tx(x[near]),bw=Math.min(182,right-left-6)
      const step=Math.min(19,Math.max(12,(bottom-10)/(1+channels.length))),bh=8+step*(1+channels.length)
      const px=S.clamp(x0+12+bw>right?x0-12-bw:x0+12,left+3,right-bw-3)
      const py=Math.max(0,Math.min(top+5,bottom-bh))
      g.fillStyle=black?'#152134ee':'#f7faffef';g.fillRect(px,py,bw,bh)
      g.strokeStyle=grid;g.strokeRect(px,py,bw,bh)
      g.font=font(step<16?10:12,true);g.fillStyle=ink;g.textAlign='left'
      g.fillText(view.xName+'   '+fmt(view.x[near],6)+' '+view.xUnit,px+8,py+4+.5*step,bw-16)
      channels.forEach((c,i)=>{
        g.fillStyle=c.color
        g.fillText(c.name+'   '+fmt(view.channels[i].values[near],6)+' '+c.unit,px+8,py+4+(i+1.5)*step,bw-16)
      })
    }
  }
  function showText(node,value) {
    if(node.textContent!==value)node.textContent=value
  }
  function metricsFor(parent,rows){
    // Keep the same readout nodes during capture, even when a finger is on a series.
    while(parent.childElementCount>rows.length)parent.lastElementChild.remove()
    rows.forEach(([label,value,unit],i)=>{
      let cell=parent.children[i]
      if(!cell){
        cell=element('div','','metric')
        const number=element('b')
        number.appendChild(element('span'));number.appendChild(element('small'))
        cell.appendChild(element('span'));cell.appendChild(number);parent.appendChild(cell)
      }
      showText(cell.firstElementChild,label)
      showText(cell.lastElementChild.firstElementChild,typeof value==='string'?value:fmt(value,unit==='hPa'?7:5))
      showText(cell.lastElementChild.lastElementChild,unit||'')
    })
  }
  const statLabels=[['最小值|Min','min'],['最大值|Max','max'],['均值|Mean','mean'],['标准差|Std dev','sd'],
    ['均方根|RMS','rms'],['斜率|Slope','slope'],['积分|Integral','area']]
  function statUnit(channel,key,d) {
    const y=channel.unit,x=d.xUnit
    if(!x||key!=='slope'&&key!=='area')return y
    if(y===x&&key==='slope')return ''
    if(y.endsWith('/'+x))return key==='area'?y.slice(0,-x.length-1):y+'²'
    if(y.endsWith('/'+x+'²'))return key==='area'?y.slice(0,-1):y.slice(0,-1)+'³'
    if(key==='slope'&&y.endsWith('·'+x))return y.slice(0,-x.length-1)
    return key==='slope'?(y||'1')+'/'+x:y===x?x+'²':(y?y+'·':'')+x
  }
  function statistics(){
    const d=visible()
    if(!d)return
    const p=dialog(t('区间统计|Range statistics'))
    const range=element('p',d.xName+'  '+fmt(d.x[0],6)+' – '+fmt(d.x[d.x.length-1],6)+' '+d.xUnit+'  ·  '+d.x.length+t(' 个采样点| samples'))
    const row=element('label','','field'),sel=element('select'),table=element('table','','statistics')
    row.appendChild(element('span',t('曲线|Series')))
    d.channels.forEach((c,i)=>{const item=element('option',c.name);item.value=String(i);sel.appendChild(item)})
    row.appendChild(sel);p.appendChild(row);p.appendChild(range);p.appendChild(table)
    const refresh=()=>{
      const main=d.channels[Number(sel.value)],values=S.stats(main.values,d.x)
      empty(table)
      for(const [label,key] of statLabels) {
        const entry=element('tr')
        entry.appendChild(element('td',t(label)));entry.appendChild(element('td',fmt(values[key],8)+' '+statUnit(main,key,d)))
        table.appendChild(entry)
      }
    }
    sel.onchange=refresh;refresh()
  }
  function drawView(){
    const d=visible()
    if(d&&cursor===null)$('chart').setAttribute('aria-label',d.instrument?
      [d.title,...d.metrics.map(row=>row.join(' '))].join(' · '):d.title)
    $('fit').hidden=!zoom&&cursor===null&&selectedRow===null
    $('fit').classList.toggle('on-map',!!d?.asMap)
    const ready=!!(d&&d.x.length)
    $('blank').hidden=ready
    const idle=!ready&&!staticData&&!collecting&&!waiting
    const localFile=idle&&(!capable(spec)||!!spec.bleMetric)&&has('import')&&!!F.recordingType(spec)
    $('example').hidden=!idle||optical(spec)||!!spec.bleMetric
    $('open-recording').hidden=!localFile
    $('hint').textContent=data?.needsCalibration&&engine.rawPositions?t('请用两条已知谱线校准波长|Calibrate wavelengths with two known lines'):
      analyzed&&!ready?t('当前图表缺少可用数据，请检查采样时长和参数。|No result for this graph. Check recording length and settings.'):
      !ready&&data?.needsExposure&&engine.hadInput?
      t('缺少曝光信息，请切换到相对亮度|Exposure details are unavailable. Select Luma.'):
      idle&&capable(spec)&&spec.bleMetric?
      t('点“开始”选择已配对的蓝牙设备|Tap Start to choose a paired Bluetooth device'):
      idle&&capable(spec)&&spec.sources.includes('spectroscopy')?
      t('让竖直的谱线穿过取景框中央。点“开始”后确认取样。|Centre the vertical spectrum lines. Tap Start and confirm to sample.'):
      idle&&optical(spec)&&capable(spec)?
      t('将被测区域放在取景框中央。点“开始”后确认取样。|Centre the area to measure. Tap Start and confirm to sample.'):
      !ready&&data?.x?.length&&(data.logX||data.logY)?
      t('对数轴需要正数，请检查数据或恢复视图|Log scales need positive samples. Check data or reset the view.'):collecting?t('正在等待传感器数据…|Waiting for samples…'):waiting?t('即将开始…|Starting soon…'):
      spec&&capable(spec)?t('开始采集后在这里查看曲线|Start to see the graph here'):
      localFile?t('没有可用的传感器。打开 CSV 或 JSON 后点“分析”。|No sensor available. Open a CSV or JSON recording, then tap Analyse.'):
      t('此设备不支持该数据源|Source unavailable on this device')
    $('clear').disabled=!data?.x?.length&&!engine.hadInput
    $('insert').disabled=!ready
    $('share').disabled=!ready&&!sharing&&!pending
    $('statistics').hidden=!ready
    const summary=$('summary'),series=$('series')
    const metrics=(data?.metrics||[]).slice(0,32)
    if(ready&&data.heatmap){
      const rows=mapDetails()
      metrics.splice(0,metrics.length,...rows)
      $('chart').setAttribute('aria-label',[d.title,...rows.map(([name,v,u])=>name+' '+fmt(v,6)+' '+u)].join(' · '))
    }
    const combine=!!ready&&!metrics.length&&!series.hidden
    summary.classList.toggle('per-channel',combine)
    summary.classList.toggle('several',metrics.length>=3&&metrics.length<=6)
    summary.classList.toggle('pairs',metrics.length===4)
    series.classList.toggle('readings',combine)
    const statsRows=[]
    if(ready){
      const main=d.channels[0],stats=S.stats(main.values,d.x)
      if(!metrics.length){
        const pos=cursor===null?d.x.length-1:S.nearest(d.x,cursor)
        for(const c of d.channels){
          const value=c.values[pos]
          const name=spec.bleMetric&&!spec.plan&&!staticData?S.title(S.lookup(spec.bleMetric),zh):c.name
          metrics.push([name,value,c.unit])
          const button=series.children[c.index]
          if(button)showText(button.lastElementChild,fmt(value,5))
        }
      }
      for(const [label,key] of statLabels.slice(0,phone()?3:5))statsRows.push([t(label),stats[key],''])
    }
    metricsFor(summary,metrics);metricsFor($('stats'),statsRows)
    draw($('chart'),d)
  }
  function render(){
    if(!spec)return
    if(!staticData){
      if(engine.fault)return
      try{data=engine.view(collecting?12000:65536)}
      catch(error){
        if(collecting && spec.sources.length)post({type:'stop',run})
        collecting=false;waiting=false;clearTimeout(alarm);stopShare()
        custom=null;choose(S.lookup('acceleration'),true);reportFileError(error);return
      }
    }
    graphOptions();experimentButtons();mapMode()
    const name=staticData?data.title:S.title(spec,zh)
    $('name').textContent=name
    $('chart').setAttribute('aria-label',name)
    const noDevice=spec.plan&&!spec.sources.length
    const fixed=!staticData&&noDevice&&!spec.plan.live,reset=fixed&&spec.plan.controls.length>0
    const received=spec.plan?engine.hadInput:data.x.length>0
    const preparing=collecting&&!noDevice&&(!received||awaitingBluetooth)&&spec.id!=='tone'
    $('state').classList.toggle('live',collecting&&!preparing)
    const state=analyzed?t('文件分析|From file'):sample?t('示例数据|Sample data'):staticData?t('已载入|Loaded'):preparing?t('等待读数|Waiting for samples'):
      collecting?(noDevice?t('计算中|Calculating'):t('采集中|Recording')):waiting?t('等待开始|Waiting'):
      fixed?(spec.plan.modules.length?t('数值模型|Model'):t('本地数据|Local data')):
      spec.plan&&!engine.hadInput&&data.x.length?t('已载入|Loaded'):data.x.length && spec.id!=='tone'?t('已暂停|Paused'):capable(spec)?t('准备就绪|Ready'):t('硬件不可用|Source unavailable')
    const sampleCount=data.heatmap?('  ·  '+data.heatmap.width+' × '+data.heatmap.rows.length):null
    const preview=!staticData&&spec.plan?.preview
    const status=spec.bleMetric&&!staticData&&!analyzed&&!data.x.length?
      state+' · '+S.title(S.lookup(spec.bleMetric),zh)+' · 1 Hz':preview?(preview==='audio'?t('静音预览|Silent preview'):t('无闪光预览|No flash'))+' · '+state:state
    $('state').textContent=status+(sampleCount??(data.x.length?'  ·  '+(data.total||data.x.length)+t(' 个采样点| samples'):''))+
      (data.rate>0?'  ·  '+fmt(data.rate)+' Hz':'')+(sharing?t('  ·  演示中|  ·  Presenting'):'')
    $('settings').disabled=collecting||waiting||staticData||!!(fixed&&!reset&&!spec.formula&&!spec.plan.notes.length&&!spec.plan.preview)
    const erase=$('clear'),glyph=reset?'reset':'trash'
    erase.hidden=staticData||analyzed||spec.id==='tone'||!!(fixed&&!reset)
    erase.title=t(reset?'重置参数|Reset parameters':'清空|Clear')
    erase.setAttribute('aria-label',erase.title)
    if(erase.dataset.icon!==glyph){erase.dataset.icon=glyph;empty(erase);erase.appendChild(icon(glyph))}
    $('recording').hidden=!staticData||!imported||!F.recordingType(spec)
    $('settings').hidden=!$('recording').hidden
    $('run').disabled=!staticData&&!analyzed&&!capable(spec)
    $('run').hidden=!!fixed
    $('run').classList.toggle('danger',collecting||waiting)
    empty($('run'))
    const play=spec.id==='tone'
    $('run').appendChild(icon(staticData||analyzed?'back':waiting||play&&collecting?'stop':collecting?'pause':'play'))
    $('run').appendChild(element('span',analyzed?t('原数据|Original'):staticData?t('返回实验|Back'):waiting?t('取消|Cancel'):collecting?play?t('停止|Stop'):t('暂停|Pause'):play?t('播放信号|Play tone'):
      data.x.length?t('继续|Resume'):t('开始|Start')))
    $('insert').querySelector('span').textContent=data.heatmap?t('插入曲线|Insert slice'):t('插入白板|Insert into board')
    $('insert').setAttribute('aria-label',$('insert').querySelector('span').textContent)
    $('share').classList.toggle('on',sharing||pending)
    $('share').querySelector('span').textContent=sharing||pending?t('停止演示|Stop'):t('演示|Present')
    $('share').setAttribute('aria-label',$('share').querySelector('span').textContent)
    const names=JSON.stringify(data.channels.map(c=>[c.name,c.unit]))
    if(cache!==names){
      cache=names;empty($('series'));$('series').hidden=data.channels.length<2
      $('series').style.setProperty('--columns',[2,4].includes(data.channels.length)?2:3)
      data.channels.forEach((c,i)=>{
        const b=action('',c.name+(c.unit?' · '+c.unit:''),()=>{
          if(hidden.has(i))hidden.delete(i)
          else if(data.channels.length>hidden.size+1)hidden.add(i)
          else return
          b.classList.toggle('off',hidden.has(i));b.setAttribute('aria-pressed',String(!hidden.has(i)))
          if(hidden.has(i))showText(b.lastElementChild,'—')
          drawView()
        })
        b.title=b.textContent
        b.appendChild(element('b','—'))
        b.classList.toggle('off',hidden.has(i))
        b.style.setProperty('--dot',paint(c,i))
        b.setAttribute('aria-pressed',String(!hidden.has(i)))
        $('series').appendChild(b)
      })
    }
    drawView()
  }
  let curveOnly=false,selectedRow=null
  const pointers=new Map()
  let gesture=null
  const chart=$('chart')
  function onZoom(factor,fraction,anchor){
    const len=data.x.length
    const [start,end]=zoom||[0,len]
    const span=S.clamp(Math.round((end-start)*factor),Math.min(8,len),len)
    const lo=S.clamp(Math.round((anchor===undefined?start+(end-start)*fraction:anchor)-span*fraction),0,len-span)
    zoom=span===len?null:[lo,lo+span];cursor=null;drawView()
  }
  const px=e=>e.clientX-chart.getBoundingClientRect().left
  const fraction=x=>S.clamp((x-geometry.left)/(geometry.right-geometry.left),0,1)
  chart.onpointerdown=e=>{
    if(!geometry||!data.x.length)return
    chart.setPointerCapture(e.pointerId);pointers.set(e.pointerId,px(e))
    const [a,b]=Array.from(pointers.values()),[lo,hi]=zoom||[0,data.x.length]
    gesture={start:a,lo,hi,distance:b==null?0:Math.abs(a-b),anchor:lo+(hi-lo)*fraction(b==null?a:(a+b)/2)}
  }
  chart.onpointermove=e=>{
    if(!pointers.has(e.pointerId)||!gesture ||!geometry)return
    pointers.set(e.pointerId,px(e))
    if(geometry.heat){
      const {top,bottom}=geometry,rows=data.heatmap.rows
      const y=e.clientY-chart.getBoundingClientRect().top
      pickCell(Math.floor(rows.length*(bottom-y)/(bottom-top)),Math.floor(data.heatmap.width*fraction(px(e))))
      return
    }
    const [a,b]=Array.from(pointers.values()),g=gesture
    if(b!=null && g.distance) {
      zoom=[g.lo,g.hi];onZoom(g.distance/Math.max(1,Math.abs(a-b)),fraction((a+b)/2),g.anchor)
    }else if(zoom && Math.abs(g.start-a)>8) {
      zoom=[g.lo,g.hi];onZoom(1,fraction(a),g.anchor)
    }else {
      const x=geometry.xmin+(geometry.xmax-geometry.xmin)*fraction(a)
      cursor=geometry.logX?geometry.rawX[S.nearest(geometry.axisX,x)]:x;drawView()
    }
  }
  chart.onpointerup=e=>{
    if(gesture&&pointers.size===1&&Math.abs(px(e)-gesture.start)<8 && !gesture.distance)chart.onpointermove(e)
    pointers.delete(e.pointerId);gesture=null
  }
  chart.onpointercancel=e=>{pointers.delete(e.pointerId);gesture=null}
  chart.onwheel=e=>{if(!geometry||geometry.heat||!data.x.length)return;e.preventDefault();onZoom(e.deltaY<0?.8:1.25,fraction(px(e)))}
  chart.onkeydown=e=>{
    if(!geometry||!data?.x?.length||e.ctrlKey||e.metaKey||e.altKey)return
    const k=e.key
    if(geometry.heat && ['ArrowUp','ArrowDown','ArrowLeft','ArrowRight','Home','End','0'].includes(k)){
      e.preventDefault()
      if(k==='0'){resetPlot();return}
      const i=currentBin(),r=data.row
      pickCell(k==='ArrowUp'?r+1:k==='ArrowDown'?r-1:r,
        k==='Home'?0:k==='End'?data.x.length-1:k==='ArrowLeft'?i-1:k==='ArrowRight'?i+1:i)
      return
    }
    if(geometry.heat)return
    if(!['Home','End','ArrowLeft','ArrowRight','+','=','-','0'].includes(k))return
    e.preventDefault()
    if(k==='0'){resetPlot();return}
    const selected=geometry.logX&&cursor!==null?Math.log10(cursor):cursor
    const position=selected===null?.5:S.clamp((selected-geometry.xmin)/(geometry.xmax-geometry.xmin),0,1)
    if(k==='+'||k==='='||k==='-'){onZoom(k==='-'?1.5:2/3,position);return}
    const samples=visible()
    if(!samples)return
    const n=samples.x.length
    const current=cursor===null?(k==='ArrowLeft'?n:-1):S.nearest(samples.x,cursor)
    const index=k==='Home'?0:k==='End'?n-1:S.clamp(current+(k==='ArrowLeft'?-1:1),0,n-1)
    cursor=samples.x[index]
    drawView()
    chart.setAttribute('aria-label',[samples.title,samples.xName+' '+fmt(cursor,6)+' '+samples.xUnit,
      ...samples.channels.map(c=>c.name+' '+fmt(c.values[index],6)+' '+c.unit)].join(' · '))
  }
  $('fit').onclick=resetPlot
  $('slice').onclick=()=>{
    if(!data?.heatmap)return
    curveOnly=!curveOnly;zoom=null
    if(!curveOnly)offsets=[]
    mapMode();drawView()
  }

  let sharedTarget=''
  function stopShare(){
    if(sharing||pending)post({type:'share',enabled:false})
    sharing=false;pending=false;clearInterval(streamTimer)
  }
  function stop(all=false,fromHost=false){
    if(processing)closeDialog()
    awaitingCamera=false;nativeOptical=false;awaitingBluetooth=false
    const active=collecting||waiting
    clearTimeout(alarm)
    if(collecting) {
      if(!fromHost&&(spec.sources.length||spec.id==='tone'))post({type:'stop',run})
      if(spec.plan){
        engine.pause(performance.now()/1000)
        baseTime=engine.time+(spec.sources.includes('spectroscopy')&&engine.hadInput?1/opts.rate:0)
      }
      const b=engine.buffers.get(spec.sources[0])
      if(b&&b.length)baseTime=Math.max(baseTime,b.at(-1)[0]+1/(engine.rate||opts.rate))
    }
    collecting=false;waiting=false
    if(all||spec?.bleMetric)stopShare()
    if(active&&!all)render()
  }
  function clearData(){
    stop(true);staticData=false;sample=false;analyzed=false;imported=null;engine=newEngine(spec,opts);resetView();list();render()
  }
  function start(){
    if(analyzed){openData(imported,false,true);return}
    if(staticData){clearData();return}
    if(collecting||waiting){stop();return}
    if(!capable(spec)||spec.plan&&!spec.plan.live||spec.bleMetric&&document.hidden)return
    // Permission to present one dataset does not include a new capture.
    stopShare()
    const begin=()=>{
      waiting=false;collecting=true;run++;startTime=performance.now();lastActivity=startTime;zoom=null;cursor=null
      if(spec.plan)engine.resume(startTime/1000,Date.now()/1000)
      if(spec.id==='tone'){
        post({type:'tone',run,frequency:opts.baseFrequency,endFrequency:opts.endFrequency,
          duration:opts.duration,amplitude:opts.amplitude})
        alarm=setTimeout(()=>stop(),opts.duration*1000+80)
      }else{
        awaitingCamera=optical(spec)
        nativeOptical=awaitingCamera&&has('nativeOpticalActivity')
        awaitingBluetooth=!!spec.bleMetric
        if(awaitingBluetooth)post({type:'start',run,sources:['bluetooth'],rate:1,bleMetric:spec.bleMetric})
        else{
          if(spec.sources.length) {
            const request={type:'start',run,sources:spec.sources,rate:opts.rate}
            if(spec.plan?.sourceRates) request.sourceRates=spec.plan.sourceRates.slice()
            post(request)
          }
          if(opts.seconds>0)alarm=setTimeout(()=>stop(),opts.seconds*1000)
        }
      }
      render()
    }
    if(opts.delay&&!spec.bleMetric){waiting=true;alarm=setTimeout(begin,opts.delay*1000);render()}
    else begin()
  }
  let emitted=0
  function accept(e){
    if(!collecting||e.run!==run)return
    if(spec.bleMetric){
      if(document.hidden){stop(true);render();return}
      if(e.type!=='samples'||e.source!=='bluetooth'||e.bleMetric!==spec.bleMetric)return
    }else if(e.source==='bluetooth'||e.bleMetric!==undefined)return
    if(e.type==='spectrum'&&spec.sources.includes('spectroscopy')){
      if(document.hidden&&!nativeOptical){stop(true);render();return}
      const current=engine.exposureNormalized
      if(engine.spectrum(e,baseTime)){
        if(current!==undefined&&current!==engine.exposureNormalized)stopShare()
        awaitingCamera=false;dirty=true;lastActivity=performance.now()
      }
      return
    }
    if(e.type==='samples' && Array.isArray(e.rows) && e.rows.length<=512){
      if(e.source==='camera'&&document.hidden&&!nativeOptical){stop(true);render();return}
      const rows=e.rows.map(r=>Array.isArray(r)&&r.length<=8&&Number.isFinite(r[0])&&r[0]>=0?[r[0]+baseTime,...r.slice(1)]:null)
      if(engine.ingest(e.source,rows,e.details)){
        // Device selection and the system permission sheet take no time
        // away from timed Bluetooth experiments.
        if(awaitingBluetooth&&opts.seconds>0)alarm=setTimeout(()=>stop(),opts.seconds*1000)
        awaitingCamera=false;awaitingBluetooth=false;dirty=true;lastActivity=performance.now()
      }
    }
    if(e.type==='audio'&&spec.sources.includes('audio')&&engine.audio(e.t+baseTime,e.rate,e.samples)){
      dirty=true;lastActivity=performance.now()
      if(spec.id==='sonar' && emitted!==run){
        emitted=run
        post({type:'tone',run,frequency:1200,endFrequency:5200,duration:0.012,amplitude:.08})
        clearTimeout(alarm);alarm=setTimeout(()=>stop(),280)
      }
    }
  }
  function share(target){
    closeDialog()
    if(!has(target)||!visible()||sharing||pending)return
    pending=true;sharedTarget=target;shareTime=performance.now()
    if(!post({type:'share',target,enabled:true,frame:wire()}))pending=false
    render()
  }
  function showShare(){
    if(sharing||pending){stopShare();render();return}
    const p=dialog(t('演示图表|Present chart'))
    p.appendChild(element('p',t('只发送当前图表中可见的曲线。接收端可查看数值和单位。|Only visible series, values and units are sent to the viewer.')))
    if(data.heatmap)p.appendChild(element('p',t('热图仅共享选中行的曲线|Only the selected row of this heat map is shared')))
    if(has('lab'))p.appendChild(action('share',t('同传配对设备|Paired InkCast device'),()=>share('lab')))
    if(has('cloud'))p.appendChild(action('cloud',t('云协作 · 同一账号|Cloud · Same account'),()=>share('cloud')))
  }
  function insert(){
    if(!has('insert')||!visible())return
    stop(true);render()
    const view=visible(),canvas=element('canvas')
    let frame,dataset
    try{
      frame=S.frame(view,++seq,false)
      dataset=S.dataset(view,frame.seq)
    }catch(_){
      notify(t('数据量过大，请缩短时间范围或减少可见曲线后再插入。|Reduce the time range or hide some series before inserting this chart.'))
      return
    }
    draw(canvas,view,true)
    const png=canvas.toDataURL('image/png').split(',')[1]
    if(!png||png.length>2796200){notify(t('图表图片过大|Chart image is too large'));return}
    post({type:'insert',frame,png,dataset})
  }
  function requestFile(){stop(true);render();closeDialog();post({type:'import'})}
  function file(e){
    try{
      const f=F.read(e.content,e.name,config.locale)
      if(f.data)openData(f.data,false,true)
      else if(f.spec){choose(f.spec,true);custom=f;group='all';$('search').value='';list()}
    }catch(error){
      reportFileError(error)
    }
  }
  function exportData(ext){
    try{
      const event=F.write(visible(),ext)
      post(event);closeDialog()
    }catch(error){notify(error.message==='size'?t('文件过大，请缩小图表范围。|File too large. Zoom in and try again.'):t('无法导出当前数据|Unable to export data'))}
  }
  function options(){
    const p=dialog(t('实验操作|Experiment actions'))
    if(has('import'))p.appendChild(action('folder',t('打开实验或数据|Open an experiment or data'),requestFile))
    if(has('external'))p.appendChild(action('share',t('连接远程实验|Connect to a remote experiment'),()=>{stop(true);closeDialog();post({type:'external',action:'connect'})}))
    const ready=visible()
    if((ready&&!data.logY&&!data.heatmap)||offsets.length){
      p.appendChild(action('zero',offsets.length?t('取消归零|Reset offset'):t('以当前读数归零|Set current reading to zero'),()=>{
        offsets=offsets.length?[]:data.channels.map(c=>c.values[c.values.length-1])
        closeDialog();drawView()
      }))
    }
    if(ready){
      if(data.heatmap)p.appendChild(element('p',t('导出选中行的曲线|Export the selected row as a curve')))
      if(has('export')){
        for(const ext of ['csv','xlsx','json','zip'])p.appendChild(action('export',t('导出|Export')+' · '+ext.toUpperCase(),()=>exportData(ext)))
        p.appendChild(action('export',t('导出曲线 · phyphox|Export graph · phyphox'),()=>exportData('phyphox')))
      }
    }
    if(has('export')&&!staticData&&custom&&custom.spec===spec)p.appendChild(action('export',t('导出原实验定义|Export original definition'),()=>{
      post({type:'export',name:'experiment.phyphox',content:custom.xml});closeDialog()
    }))
    p.appendChild(action('data',t('查看示例数据|View sample data'),()=>{closeDialog();example()}))
  }
  function back(){
    if(!$('veil').hidden){closeDialog();return}
    if(document.body.classList.contains('focus')){toggleFocus();return}
    if(collecting||waiting){stop();return}
    if(sharing||pending){stopShare();render();return}
    if(analyzed){openData(imported,false,true);return}
    if(staticData&&imported){clearData();return}
    if(phone() && document.body.classList.contains('detail')){document.body.classList.remove('detail');return}
    stop(true);post({type:'close'})
  }
  function toggleFocus(){
    document.body.classList.toggle('focus');requestAnimationFrame(drawView)
  }
  function receive(event){
    let e=event
    if(typeof e==='string'){try{e=JSON.parse(e)}catch(_){return}}
    if(!e||typeof e.type!=='string')return
    if(e.type==='configure'){
      if(!Array.isArray(e.sources)||!Array.isArray(e.features))return
      if(processing)closeDialog()
      if((sharing||pending)&&!e.features.includes(sharedTarget))stopShare()
      if((collecting||waiting)&&spec.sources.some(s=>!e.sources.includes(s))||
        nativeOptical&&!e.features.includes('nativeOpticalActivity'))stop(true)
      config=e;zh=/^zh/i.test(e.locale||'zh');dark=!!e.dark;translate()
      if(!e.sources.includes('spectroscopy'))spectrumOption=null
      else if(!spectrumOption||spectrumOption.language!==zh)spectrumOption={...E.spectrumPreset(zh),language:zh}
      if(!e.sources.includes('camera'))cameraOption=null
      else if(!cameraOption||cameraOption.language!==zh)cameraOption={...E.cameraPreset(zh),language:zh}
      if(!spec)choose(S.specs.find(s=>s.id==='acceleration'&&capable(s))||S.specs.find(capable)||S.specs[0],false)
      else{engine.zh=zh;list();cache=null;render()}
      if(e.dataset && S.valid(e.dataset,65536))openData(e.dataset)
      else if(e.frame && S.valid(e.frame,256))openData(e.frame)
    }else if(e.type==='samples'||e.type==='audio'||e.type==='spectrum')accept(e)
    else if(e.type==='pause'){stop(true);render()}
    else if(e.type==='stopped'&&['camera','spectroscopy','bluetooth'].includes(e.source)&&collecting&&e.run===run&&spec.sources.includes(e.source)){
      stop(true,true);render()
    }
    else if(e.type==='error'){
      if(e.run && e.run!==run)return
      if(e.run)stop()
      if(pending)stopShare()
      notify(S.safe(e.message,180,t('实验被中断|Experiment interrupted')));render()
    }else if(e.type==='file')file(e)
    else if(e.type==='frame' && S.valid(e.frame,256)) openData(e.frame)
    else if(e.type==='sharing'){
      if(!pending&&!sharing){if(e.enabled)post({type:'share',enabled:false});return}
      pending=false;sharing=e.enabled===true
      if(!sharing)stopShare()
      else{
        clearInterval(streamTimer)
        streamTimer=setInterval(()=>{
          if(!sharing || !visible())return
          if(!collecting&&performance.now()-shareTime<4000)return
          post({type:'frame',frame:wire()});shareTime=performance.now()
        },350)
      }
      render()
    }
  }
  for(const el of document.querySelectorAll('[data-icon]'))el.insertBefore(icon(el.dataset.icon),el.firstChild)
  $('statistics').onclick=statistics;$('settings').onclick=showOptions;$('actions').onclick=options;$('example').onclick=example
  $('recording').onclick=inspectFile
  $('open-recording').onclick=()=>{if(has('import')&&!$('open-recording').hidden)requestFile()}
  $('open').onclick=requestFile;$('insert').onclick=insert;$('share').onclick=showShare
  $('dismiss').onclick=closeDialog;$('veil').onclick=e=>{if(e.target===$('veil'))closeDialog()}
  $('search').oninput=()=>{list();$('listing').scrollTop=0};$('expand').onclick=toggleFocus;$('back').onclick=back;$('run').onclick=start
  $('clear').onclick=()=>{
    const reset=spec.plan&&!spec.plan.live
    const p=dialog(t(reset?'恢复实验默认参数？|Restore default parameters?':'清空本次采集？|Clear this recording?'))
    const clear=action(reset?'reset':'trash',t(reset?'重置参数|Reset parameters':'清空数据|Clear recording'),()=>{
      const graph=reset?engine.graph:0
      clearData()
      if(graph){engine.select(graph);resetChart();render()}
      closeDialog()
    })
    clear.className='primary danger';p.appendChild(clear)
  }
  window.addEventListener('resize',()=>requestAnimationFrame(drawView))
  // A native permission sheet can briefly hide the WebView before the first
  // sample. Hosts still cancel pending requests when the app backgrounds.
  document.addEventListener('visibilitychange',()=>{if(document.hidden){
    // Android's foreground measurement Activity owns the camera and its
    // timeout. Its WebView can only receive numeric readings for this run.
    if(awaitingCamera||nativeOptical)stopShare()
    else stop(true)
    render()
  }})
  document.addEventListener('keydown',e=>{if(e.key==='Escape'){e.preventDefault();back()}})
  window.addEventListener('pagehide',()=>stop(true))
  window.addEventListener('pageshow',event=>{if(event.persisted)render()})
  setInterval(()=>{
    if(collecting&&spec.plan&&!spec.sources.length){
      engine.tick(baseTime+(performance.now()-startTime)/1000)
      dirty=true;lastActivity=performance.now()
    }
    if(dirty){dirty=false;render()}
    if(collecting&&spec.id!=='tone'&&!(nativeOptical&&document.hidden)&&performance.now()-lastActivity>30000){
      stop(true);render();notify(t('没有收到数据，已停止采集。|No samples received. Capture stopped.'))
    }
    if(pending&&performance.now()-shareTime>130000){stopShare();render()}
  },100)
  window.InkLab={receive,back}
  if(!post({type:'ready'}))receive({type:'configure',locale:navigator.language,dark:false,sources:[],features:[]})
})()
