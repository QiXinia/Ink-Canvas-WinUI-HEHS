// End-to-end drawing and measurement checks in the isolated lab WebView.
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { setTimeout as delay } from 'node:timers/promises'

const locationFields=['t','lat','lon','z','zwgs84','v','dir','accuracy','zAccuracy','status','satellites']
const outputs=fields=>fields.map(key=>'<output component="'+key+'">'+key+'</output>').join('')
const containers=fields=>fields.map(key=>'<container size="16">'+key+'</container>').join('')
const speedometer=`<phyphox version="1.21"><title>速度表</title>
  <data-containers>${containers(locationFields)}</data-containers>
  <input><location>${outputs(locationFields)}</location></input>
  <views><view label="速度表"><stack>
    <geometry shape="circle" radius=".48" color="788dac15"/>
    <scale shape="circular" radius=".42" ticStep="10" min="0" max="60" minorTics="4"
      ticLength="-.04" minorTicLength="-.02" valueDistance="-.1" unit="km/h" label="车速" labelPositionY=".79"/>
    <transform><input as="rotate" min="0" max="16.6666666666667" mapMin="-2.35619449" mapMax="2.35619449"
      clamp="true">v</input><geometry shape="line" startX=".5" startY=".5" endX=".5" endY=".14" lineColor="0067c0" lineWidth=".017"/></transform>
    <geometry shape="circle" radius=".037" color="0067c0"/>
    <value label="车速" unit="@kilo_meter_per_hour" factor="3.6"><input>v</input></value>
    <value label="海拔" unit="m"><input>z</input></value>
    <value label="垂直精度" unit="m"><input>zAccuracy</input></value>
    <value label="可用卫星"><input>satellites</input></value>
  </stack></view></views></phyphox>`
const magnet=`<phyphox><title>磁场</title><data-containers>${containers(['t','x','abs','accuracy'])}</data-containers>
  <input><sensor type="magnetic_field">${outputs(['t','x','abs','accuracy'])}</sensor></input>
  <views><view label="磁场"><graph label="场强"><input axis="x">t</input><input axis="y">abs</input></graph>
    <value label="精度"><input>accuracy</input></value>
  </view></views></phyphox>`

export async function checkLabViews(js,screenshot,resize,command) {
  // A malformed or filtered row must not shift a later sample's metadata.
  const evaluate=(xml,body)=>js('(()=>{const s=InkExperiments.parse('+JSON.stringify(xml)+').spec,'+
    'e=new InkExperiments.Engine(s,s.hints,false);'+body+'})()')
  const rows=await evaluate(speedometer,`
    const current=()=>Object.fromEntries([...e.columns].map(([id,b])=>[id,b.current]))
    e.ingest('location',[[0,31,114,205,5,7],[1,1],[2,32,114,210,6,9]],
      [{z:153},{z:1000},{z:162,zwgs84:210,dir:270,zAccuracy:2,status:1,satellites:11}])
    const full=current()
    e.ingest('location',[[3,31,114,222,5,7]],[{z:2},{z:4}])
    const short=current()
    e.ingest('location',[[4,31,114,224,5,7]],[{z:'400',dir:420,zAccuracy:-1,status:8,satellites:1.5}])
    return [full,short,current(),e.view().channels[0].values]`)
  assert.deepEqual(rows[0],{t:2,lat:32,lon:114,z:162,zwgs84:210,v:6,dir:270,accuracy:9,zAccuracy:2,status:1,satellites:11})
  for(const row of rows.slice(1,3)){
    assert.equal(row.v,5)
    for(const field of ['z','zwgs84','dir','zAccuracy','satellites','status'])assert.equal(row[field],null)
  }
  assert.deepEqual(rows[3],[18,21.6,18,18])
  const compass=await evaluate(magnet,`
    e.ingest('magnetic',Array.from({length:7},(_,i)=>[i,3,4,0]),
      [-1,0,1,2,3,4,0.5].map(accuracy=>({accuracy})))
    return [e.columns.get('accuracy').values,e.view().channels[0].values,e.view().metrics]`)
  assert.deepEqual(compass,[[-1,0,1,2,3,null,null],Array(7).fill(5),[]])
  for(const bad of [speedometer.replace('as="rotate"','as="innerHTML"'),
    speedometer.replace('min="0" max="16.6666666666667"','min="0" max="0"'),
    speedometer.replace('minorTics="4"','minorTics="999999"')]) {
    await assert.rejects(()=>evaluate(bad,'return e.view()'),/unsupported|invalid|budget/)
  }
  await resize(360,760)
  await js("InkLab.receive({...configure,sources:['location']});InkLab.receive({type:'file',name:'local.phyphox',content:"+JSON.stringify(speedometer)+"})")
  await js("tap('run')")
  assert.deepEqual(await js("lastMessage('start').sources"),['location'])
  await js(`InkLab.receive({type:'samples',run:lastMessage('start').run,source:'location',
    rows:[[0,31,114,203,6,7],[1,31,114,204,10,6]],
    details:[{z:155,zAccuracy:1,satellites:8},{z:156,zAccuracy:1.5,satellites:9}]})`)
  await delay(220)
  assert.match(await js("el('summary').textContent"),/36.*km\/h.*156.*1.5.*9/)
  const needle=await js(`(()=>{
    const canvas=el('chart'),{width:w,height:h}=canvas,ctx=canvas.getContext('2d')
    const pixels=ctx.getImageData(0,0,w,h).data
    let n=0,x=0,y=0
    for(let i=0;i<w*h;i++)if(pixels[i*4]<20&&pixels[i*4+2]>170&&pixels[i*4+3]>160){
      x+=i%w-w/2;y+=Math.floor(i/w)-h/2;n++
    }
    return [n,Math.atan2(x,-y)]
  })()`)
  assert.ok(needle[0]>40 && Math.abs(needle[1]-.15*Math.PI)<.04,JSON.stringify(needle))
  await js("tap('run')")
  await screenshot('phone-speed-dial')
  await resize(1080,690)
  await screenshot('tablet-speed-dial')
  await js("tap('insert')")
  assert.deepEqual(await js("lastMessage('insert').frame.channels.map(c=>[c.unit,c.values])"),[['km/h',[21.6,36]]])
  assert.equal(await js("'instrument' in lastMessage('insert').frame"),false)
  const logarithmic=`<phyphox><title>频率响应</title>
    <data-containers>
      <container size="8" init="0,1,2,5,10,50,100,1000">frequency</container>
      <container size="8" init="100,0.01,0.1,0,1,-1,10,100">power</container>
    </data-containers>
    <views><view label="测量"><graph logX="true" logY="true" labelX="频率" unitX="Hz" labelY="增益" unitY="V">
      <input axis="x">frequency</input><input axis="y">power</input></graph></view></views>
  </phyphox>`
  const projected=await evaluate(logarithmic,`
    const v=InkPlots.logSamples(e.view()),a=InkPlots.project(v)
    return [v.blocks,v.x,a.x,a.channels[0].values,v.channels[0].values,
      InkPlots.logarithmicTicks([{value:-2},{value:0},{value:3}]).map(o=>o.label)]`)
  assert.deepEqual(projected,[[1,1,2,3,3],[1,2,10,100,1000],[0,Math.log10(2),1,2,3],[-2,-1,0,1,2],[.01,.1,1,10,100],['0.01','1','1000']])
  assert.equal(await evaluate(logarithmic,'const d=e.view();d.channels[0].values.fill(-1);return InkPlots.logSamples(d)'),null)
  const openPlot=xml=>js("InkLab.receive({type:'file',name:'local.phyphox',content:"+JSON.stringify(xml)+"})")
  const key=key=>js("el('chart').dispatchEvent(new KeyboardEvent('keydown',{key:"+JSON.stringify(key)+",bubbles:true,cancelable:true}))")
  await openPlot(logarithmic)
  await key('Home');await key('ArrowRight')
  assert.match(await js("el('chart').getAttribute('aria-label')"),/频率 2 Hz.*增益 0.1 V/)
  await key('End')
  assert.match(await js("el('chart').getAttribute('aria-label')"),/频率 1000 Hz.*增益 100 V/)
  await js("tap('insert')")
  assert.deepEqual(await js("lastMessage('insert').frame.x"),[1,2,10,100,1000])
  assert.deepEqual(await js("lastMessage('insert').dataset.channels[0].values"),[.01,.1,1,10,100])
  console.log('PASS log scales, positive domains, gaps, keyboard readings and physical chart values')
  const history=`<phyphox><title>声谱历史</title>
    <data-containers>
      <container size="32" init="${Array(4).fill('100,200,300,400,500,600,700,800').join(',')}">x</container>
      <container size="32" init="${[1,2,3,4].flatMap(v=>Array(8).fill(v)).join(',')}">t</container>
      <container size="32" init="1,10,100,0,100,10,1,1,2,5,42,90,100,30,10,1,1,3,6,10,50,100,64,8,1,10,80,100,64,20,10,4">z</container>
    </data-containers>
    <views><view label="时频"><graph label="声谱" style="map" mapWidth="8" logZ="true"
      labelX="频率" unitX="Hz" labelY="时间" unitY="s" labelZ="幅度" unitZ="mV" interpolateMapColors="false"
      mapColor1="1b294d" mapColor2="037ca5" mapColor3="ffe988">
      <input axis="x">x</input><input axis="y">t</input><input axis="z">z</input></graph></view></views>
  </phyphox>`
  assert.deepEqual(await evaluate(history,`
    const a=e.view(),m=a.heatmap
    for(const [i,b] of Array.from(e.columns.values()).entries())b.append([i])
    const c=e.view()
    return [m.width,m.rows.length,m.min,m.max,a.row,a.x[3],a.channels[0].values[3],
      c.heatmap.rows.map(v=>v.y),c.x[3],c.channels[0].values[3]]`),
    [8,4,1,100,3,400,100,[2,3,4],400,100])
  for(const xml of [history.replace('mapWidth="8"','mapWidth="-1"'),
    history.replace('mapWidth="8"','mapWidth="4097"'),
    history.replace('mapColor1="1b294d"','mapColor1="url(x)"'),
    history.replace('axis="z"','axis="y"'),history.replace('<input axis="z"','<output axis="z"').replace('z</input>','z</output>')]){
    await assert.rejects(()=>evaluate(xml,'return e.view()'),/invalid|unsupported|budget/)
  }
  await resize(360,760);await openPlot(history)
  assert.match(await js("el('summary').textContent"),/时间4s.*频率400Hz.*幅度100mV/)
  const sampleCell=(r,k)=>js(`(()=>{
    const a=el('chart'),{left,top}=a.getBoundingClientRect(),x=51+(a.width-72)*(${k}+.5)/8,y=52+(a.height-91)*(3.5-${r})/4
    return {x:left+x,y:top+y,color:[...a.getContext('2d').getImageData(x,y,1,1).data]}
  })()`)
  for(const [i,rgba] of [[0,[27,41,77,255]],[1,[3,124,165,255]],[2,[255,233,136,255]]]){
    assert.deepEqual((await sampleCell(0,i)).color,rgba)
  }
  await screenshot('phone-spectrum-history')
  const {x,y}=await sampleCell(1,2)
  await command('Input.dispatchTouchEvent',{type:'touchStart',touchPoints:[{x,y}]})
  await command('Input.dispatchTouchEvent',{type:'touchEnd',touchPoints:[]})
  await delay(100)
  const label=()=>js("el('chart').getAttribute('aria-label')")
  assert.match(await label(),/时间 2 s.*频率 300 Hz.*幅度 42 mV/)
  await key('ArrowUp');await key('ArrowRight')
  assert.match(await label(),/时间 3 s.*频率 400 Hz.*幅度 10 mV/)
  await key('ArrowDown');await key('ArrowLeft')
  await js("tap('slice')")
  assert.equal(await js("el('slice').textContent"),'返回热图')
  await screenshot('phone-spectrum-curve')
  await js("tap('slice');tap('share');el('panel').querySelectorAll('button')[1].click()")
  const scanFrame=()=>js("lastMessage('share').frame")
  assert.match((await scanFrame()).channels[0].name,/2 s/)
  const approved=(await scanFrame()).title
  await delay(30);await js("tap('share')");await key('ArrowUp')
  await js("tap('share');el('panel').querySelectorAll('button')[1].click()")
  assert.equal((await scanFrame()).title,approved)
  assert.match((await scanFrame()).channels[0].name,/3 s/)
  await delay(30);await js("tap('share')");await key('ArrowDown')
  await js("tap('insert')")
  assert.deepEqual(await js("lastMessage('insert').dataset.channels"),[{name:'幅度',unit:'mV',values:[2,5,42,90,100,30,10,1]}])
  assert.equal(await js("'heatmap' in lastMessage('insert').frame || 'heatmap' in lastMessage('insert').dataset"),false)
  assert.match(await js("lastMessage('insert').frame.title"),/2 s/)
  await resize(1080,690);await key('0')
  assert.match(await label(),/时间 4 s.*频率 400 Hz.*幅度 100 mV/)
  await screenshot('tablet-spectrum-history')
  console.log('PASS heat-map palette, ring alignment, touch, keyboard, row selection and local-only matrix')
  const optical=['t','luma','red','green','blue','hue','saturation','value','linearRed','linearGreen',
    'linearBlue','luminance','iso','shutterSpeed','aperture']
  const light=`<phyphox><title>曝光校正</title><data-containers>${containers(optical)}</data-containers>
    <input><camera feature="photometric" auto_exposure="true" x1=".4" x2=".6" y1=".4" y2=".6">
      ${outputs(optical)}</camera></input>
    <views><view label="曝光"><camera-gui label="中心"/>
      <graph label="归一亮度" unitY="a.u."><input axis="x">t</input><input axis="y">luminance</input></graph>
      <stack><image src="hue_bar.png"/><transform><input as="translateX" min="0" max="360" mapMax=".9">hue</input>
      <geometry shape="line" startX=".05" endX=".05" startY=".18" endY=".5" lineColor="white"/></transform>
      <value label="色相" unit="°"><input>hue</input></value></stack>
    </view></views></phyphox>`
  const available=await evaluate(light,`
    const ref={iso:200,shutterSpeed:1/60,aperture:2,redLinearMean:.5,greenLinearMean:.25,blueLinearMean:.1}
    e.ingest('camera',[
      [0,.5,.5,.5,.5,45,.75,1],[1,.2,.2,.2,.2,70,.5,.5],[2,.2,.2,.2,.2,80,.5,.5],
      [3,.2,.2,.2,.2,90,.5,.5],[4,.2,.2,.2,.2,100,.5,.5]],
      [ref,{}, {...ref,shutterSpeed:0},{...ref,greenLinearMean:1.2},{...ref,iso:'100'}])
    const a=e.view()
    e.select(s.plan.graphs.length-1)
    return [s.sources,s.hints.rate,a.x,a.channels[0].values,e.view().channels[0].values,
      ...['linearRed','linearGreen','linearBlue','iso','shutterSpeed'].map(k=>e.columns.get(k).values)]`)
  assert.deepEqual(available.slice(0,3),[['camera'],10,[0]])
  assert(Math.abs(available[3][0]-(.2126+.7152*.5+.0722*.2))<1e-9)
  assert.deepEqual(available.slice(4),[[.5,.2,.2,.2,.2],[1,null,null,1,null],[.5,null,null,null,null],
    [.2,null,null,.2,null],[200,null,200,200,null],[1/60,null,null,1/60,1/60]])
  for(const xml of [light.replace('.4','.1'),light.replace('photometric','spectroscopy'),
    light.replace('auto_exposure="true"','auto_exposure="false"'),
    light.replace('hue_bar.png','https://invalid.example/img.png'),
    light.replace('hue_bar.png','../hue_bar.png'),light.replace('src="hue_bar.png"','src="hue_bar.png" href="x"'),
    light.replace('component="luma"','component="image"'),light.replace('</input>','<sensor type="light"><output component="x">luma</output></sensor></input>')]){
    await assert.rejects(()=>evaluate(xml,'return e.view()'),/unsupported|invalid/)
  }
  await resize(360,760)
  const starts=()=>js("sent.filter(e=>e.type==='start').length")
  const beforeCamera=await starts()
  await js("InkLab.receive({...configure,sources:['camera']})")
  await openPlot(light)
  assert.equal(await starts(),beforeCamera)
  await js("tap('run')")
  assert.equal(await starts(),beforeCamera+1)
  assert.deepEqual(await js("[lastMessage('start').sources,lastMessage('start').rate]"),[['camera'],10])
  const cameraSamples=`InkLab.receive({type:'samples',run:lastMessage('start').run,source:'camera',rows:
    [[0,.2126,1,0,0,0,1,1],[.1,.7152,0,1,0,120,1,1],[.2,.0722,0,0,1,240,1,1]]})`
  await js(cameraSamples)
  await delay(220)
  assert.match(await js("el('hint').textContent"),/缺少曝光信息/)
  assert.equal(await js("el('insert').disabled"),true)
  await js("el('graphs').children[1].click()")
  assert.match(await js("el('summary').textContent"),/色相240°/)
  assert.equal(await js("performance.getEntriesByType('resource').some(r=>r.name.includes('hue_bar'))"),false)
  await js("el('graphs').lastElementChild.click()")
  assert.equal(await js("el('insert').disabled"),false)
  const stopNative=delta=>js("InkLab.receive({type:'stopped',source:'camera',run:lastMessage('start').run+"+delta+"})")
  await stopNative(-1)
  assert.equal(await js("el('run').classList.contains('danger')"),true)
  await stopNative(0)
  assert.equal(await js("el('run').classList.contains('danger')"),false)
  await js("tap('insert')")
  assert.deepEqual(await js("lastMessage('insert').dataset.channels[0].values"),[.2126,.7152,.0722])
  await js("chooseExperiment('相机测量')")
  assert.equal(await starts(),beforeCamera+1)
  assert.equal(await js("el('graphs').children.length"),5)
  await js("tap('run');"+cameraSamples)
  await delay(220)
  await js("el('graphs').children[1].click()")
  assert.deepEqual(await js("[...el('series').children].map(b=>b.style.getPropertyValue('--dot'))"),
    ['#c92737','#088450','#1565cf'])
  await screenshot('phone-camera-rgb')
  await js("InkLab.receive({...configure,sources:['gyro']})")
  assert.equal(await js("lastMessage('stop').run"),await js("lastMessage('start').run"))
  assert.equal(await js("el('run').disabled"),true)
  await js("tap('insert')")
  const inserted=await js("lastMessage('insert').dataset")
  assert.deepEqual(inserted.channels.map(c=>c.values),[[1,0,0],[0,1,0],[0,0,1]])
  assert.equal('details' in inserted,false)
  const depth=`<phyphox><title>Depth</title>
    <data-containers>${containers(['t','z'])}</data-containers>
    <input><depth mode="average">${outputs(['t','z'])}</depth></input>
    <views><view label="Depth"><depth-gui label="Depth"/></view></views>
  </phyphox>`
  assert.deepEqual(await evaluate(depth,`
    e.ingest('depth',[[0,1],[1,0],[2,-1],[3,1.25]])
    return [e.view().channels[0].values,e.view().channels[0].unit,e.view().x]`),[[1,1.25],'m',[0,3]])
  const passive=preview=>`<phyphox><title>预览</title>
    <data-containers><container size="3" init="0.2,0.4,0.1">level</container></data-containers>
    <output>${preview}</output>
  </phyphox>`
  const audioPreview='<audio loop="true"><noise><input parameter="amplitude">level</input></noise></audio>'
  const flashPreview='<flashlight><input parameter="frequency" type="value">5</input></flashlight>'
  const beforePreview=await js("sent.filter(e=>['start','tone','flashlight'].includes(e.type)).length")
  for(const [backend,hint,notice] of [[audioPreview,'静音预览','声音'],[flashPreview,'无闪光预览','闪光灯']]){
    const xml=passive(backend)
    await openPlot(xml)
    assert.equal(await js("el('run').hidden"),true)
    assert((await js("el('state').textContent")).includes(hint))
    await js("tap('settings')")
    assert((await js("el('panel').textContent")).includes(notice))
    await js("tap('dismiss')")
  }
  assert.equal(await js("sent.filter(e=>['start','tone','flashlight'].includes(e.type)).length"),beforePreview)
  for(const xml of [passive(audioPreview+audioPreview),passive('<url/>'),passive('<audio/>'),
    passive(audioPreview.replace('amplitude','src')),passive(flashPreview.replace('>5<','>invalid<')),
    passive(audioPreview.replace('level','missing')),passive(audioPreview.replace('noise','script').replace('noise','script')),
    depth.replace('average','closest'),depth.replace('mode=','x1="0" mode='),depth.replace('component="z"','component="x"')]){
    await assert.rejects(()=>evaluate(xml,'return e.view()'),/unsupported|invalid|budget/)
  }
  const csvData="Time [ms],Depth [cm]\\n200,75\\n300,85\\n400,105\\n500,110"
  const fileEvent="InkLab.receive({type:'file',name:'depth.csv',content:'"+csvData+"'})"
  const runAnalysis="tap('recording');el('panel').querySelector('button.primary').click()"
  await openPlot(depth)
  assert.equal(await js("el('open-recording').hidden"),false)
  await screenshot('phone-depth-idle')
  const imports=()=>js("sent.filter(e=>e.type==='import').length")
  const initialImports=await imports()
  await js("tap('open-recording')")
  assert.equal(await imports(),initialImports+1)
  await js(fileEvent)
  assert.equal(await js("el('open-recording').hidden"),true)
  assert.deepEqual(await js("[el('recording').hidden,el('settings').hidden,el('run').disabled]"),[false,true,false])
  await js("tap('recording')")
  assert.match(await js("el('panel').textContent"),/Depth \[cm\]/)
  await screenshot('phone-file-analyse')
  await js("el('panel').querySelector('button.primary').click()")
  await delay(200)
  assert.match(await js("el('state').textContent"),/文件分析/)
  await js("tap('insert')")
  const resultFile=await js("lastMessage('insert').dataset")
  assert.equal(resultFile.channels[0].unit,'m')
  assert.deepEqual(resultFile.channels[0].values,[.75,.85,1.05,1.1])
  await screenshot('phone-depth-file')
  await js("tap('run');tap('insert')")
  assert.deepEqual(await js("lastMessage('insert').dataset.channels[0].values"),[75,85,105,110])
  await js(runAnalysis+";tap('dismiss')")
  await delay(60)
  assert.equal(await js("el('recording').hidden"),false)
  await js(runAnalysis+";InkLab.receive({type:'pause'})")
  await delay(60)
  assert.equal(await js("el('recording').hidden"),false)
  await js(runAnalysis+";"+fileEvent.replace('depth.csv','other.csv'))
  await delay(60)
  assert.equal(await js("el('name').textContent"),'other')
  await js(fileEvent.replace('[cm]','[Hz]')+";tap('recording')")
  assert.equal(await js("el('panel').querySelector('button.primary')===null"),true)
  await js("tap('dismiss');InkLab.receive({type:'frame',frame:{title:'Remote',xUnit:'s',x:[0,1],channels:[{name:'Depth',unit:'m',values:[1,2]}]}})")
  assert.equal(await js("el('recording').hidden"),true)
  assert.equal(await js("sent.filter(e=>['start','tone','flashlight'].includes(e.type)).length"),beforePreview)
  // A single time base drives two physical sources without opening any hardware.
  const rotationCsv=readFileSync(new URL('../shared/physics/examples/rotation.csv',import.meta.url),'utf8')
  const rotationFile=csv=>"InkLab.receive("+JSON.stringify({type:'file',name:'rotation.csv',content:csv})+")"
  await js("InkLab.receive({...configure,sources:[]});chooseExperiment('向心加速度')")
  await js(rotationFile(rotationCsv.replace('gyro X','linear X'))+";tap('recording')")
  assert.equal(await js("el('panel').querySelector('button.primary')===null"),true)
  assert.match(await js("el('panel').textContent"),/gyro X.*linear X/)
  await js("tap('dismiss');"+rotationFile(rotationCsv)+";tap('recording')")
  assert.match(await js("el('panel').textContent"),/陀螺仪.*线性加速度/)
  await screenshot('phone-synchronized-inputs')
  await js("el('panel').querySelector('button.primary').click()")
  await delay(180)
  await js("tap('insert')")
  const rotating=await js("lastMessage('insert').dataset")
  assert.deepEqual(rotating.x,[0,.1,.2,.3,.4])
  assert.deepEqual(rotating.channels[2].values,[.25,.25,.25,.25,.25])
  assert.equal(rotating.channels[2].unit,'m')
  await screenshot('phone-synchronized-result')
  await js("tap('run');tap('insert')")
  assert.equal(await js("lastMessage('insert').dataset.channels.length"),6)
  assert.equal(await js("sent.filter(e=>['start','tone','flashlight'].includes(e.type)).length"),beforePreview)
  console.log('PASS synchronized local gyro and acceleration, six channels, board chart and original recording')
  // Spectra arrive atomically as a small set of column means. Never use
  // standard sample rows or a previous exposure for a new optical scan.
  const spectral=`(()=>{
    const positions=Array.from({length:101},(_,k)=>300+2*k)
    const channel=(centre)=>positions.map(col=>.08+.67*Math.exp(-Math.pow((col-centre)/11,2)))
    return {type:'spectrum',t:.2,positions,redLinear:channel(452),greenLinear:channel(390),blueLinear:channel(336)}
  })()`
  assert.deepEqual(await js(`(()=>{
    const s=InkExperiments.spectrumPreset(false),e=new InkExperiments.Engine(s,s.hints,false)
    const f=${spectral}
    const invalid=[{positions:[1,2]},{t:-1},{positions:Array(101).fill(200)},
      {redLinear:Array(101).fill(1.2)},{blueLinear:[]},{greenLinear:Array(101).fill(null)}]
    if(invalid.some(fields=>e.spectrum({...f,...fields})))return ['bad input accepted']
    if(e.ingest('spectroscopy',[[.1,1]]))return ['accepted generic rows']
    e.spectrum(f)
    const raw=e.view()
    const valid=e.spectrum({...f,t:.4,iso:200,aperture:1,shutterSpeed:1/60})
    const duplicate=e.spectrum(f),read=e.view()
    e.calibrate([300,700,500,400])
    e.select(2)
    const cal=e.view(),rev=cal.channels[0].values
    const reset=e.spectrum({...f,t:.6,positions:f.positions.map(x=>x+50)})
    const missing=e.view()
    return [raw.x.length,raw.exposureNormalized,raw.channels[0].unit,valid,duplicate,read.x.length,
      read.exposureNormalized,cal.x[0],cal.x.at(-1),rev[0]===read.channels[0].values.at(-1),
      Math.abs(raw.channels[0].values[0]-2*read.channels[0].values[0])<1e-8,
      reset,missing.needsCalibration,missing.x.length,missing.exposureNormalized]
  })()`),[101,false,'relative',true,false,101,true,400,700,true,true,true,true,0,false])
  await js("InkLab.receive({...configure,sources:['spectroscopy']});chooseExperiment('相机光谱')")
  assert.match(await js("el('hint').textContent"),/谱线/)
  assert.equal(await js("el('open-recording').hidden"),true)
  assert.equal(await js("el('empty-glyph').querySelector('path').getAttribute('d')===el('listing').querySelector('.active path').getAttribute('d')"),true)
  assert.ok(await js("new Set([...el('listing').querySelectorAll('.glyph path')].map(p=>p.getAttribute('d'))).size")>=30)
  await screenshot('phone-spectroscopy-idle')
  const priorSpectrum=await starts()
  await js("tap('run')")
  assert.deepEqual(await js("[lastMessage('start').sources,lastMessage('start').rate]"),[['spectroscopy'],5])
  await js("InkLab.receive({..."+spectral+",run:lastMessage('start').run-1})")
  await delay(160)
  assert.equal(await js("el('insert').disabled"),true)
  await js("InkLab.receive({..."+spectral+",run:lastMessage('start').run})")
  await delay(295)
  await js("el('graphs').children[1].click()")
  assert.equal(await js("el('series').children.length"),3)
  await screenshot('phone-camera-spectrum')
  await js("el('commands').firstElementChild.click()")
  assert.equal(await js("lastMessage('stop').run"),await js("lastMessage('start').run"))
  await js(`[...el('panel').querySelectorAll('input')].forEach((c,i)=>c.value=[300,400,300,700][i]);
    el('panel').querySelector('button.primary').click()`)
  assert.equal(await js("el('veil').hidden"),false)
  await js("el('panel').querySelectorAll('input')[2].value='500';el('panel').querySelector('button.primary').click()")
  await delay(90)
  assert.equal(await js("el('veil').hidden"),true)
  assert.equal(await js("el('notice').hidden"),true)
  await js("tap('insert')")
  const calibrated=await js("lastMessage('insert').dataset")
  assert.deepEqual([calibrated.xUnit,calibrated.x[0],calibrated.x.at(-1),calibrated.channels.length],['nm',400,700,1])
  assert.equal('positions' in calibrated||'redLinear' in calibrated,false)
  assert.equal(await starts(),priorSpectrum+1)
  await js("tap('run');InkLab.receive({type:'stopped',source:'camera',run:lastMessage('start').run})")
  assert.equal(await js("el('run').classList.contains('danger')"),true)
  await js("InkLab.receive({type:'stopped',source:'spectroscopy',run:lastMessage('start').run})")
  assert.equal(await js("el('run').classList.contains('danger')"),false)
  await resize(1080,690)
  await js("el('commands').firstElementChild.click()")
  await delay(160)
  await screenshot('tablet-spectrum-calibrate')
  await js("tap('dismiss');InkLab.receive({...configure,sources:['gyro']})")
  assert.equal(await js("el('run').disabled"),true)
  // A foreground native measurement screen hides the WebView. It is
  // authorized per run, and cannot keep other sensors or sharing alive.
  const foreground="InkLab.receive({...configure,sources:['camera','spectroscopy','gyro'],features:[...configure.features,'nativeOpticalActivity']});"
  const hide="Object.defineProperty(document,'hidden',{configurable:true,value:true});document.dispatchEvent(new Event('visibilitychange'));"
  const show="delete document.hidden;document.dispatchEvent(new Event('visibilitychange'));"
  const running=()=>js("el('run').classList.contains('danger')")
  await js(foreground+"chooseExperiment('相机测量');tap('run');"+hide+cameraSamples)
  await delay(220)
  assert.equal(await running(),true)
  await stopNative(0)
  await js(show+"el('graphs').children[1].click();tap('insert')")
  assert.equal(await js("lastMessage('insert').dataset.channels.length"),3)
  await js("tap('share');el('panel').querySelector('button').click()")
  await delay(70)
  assert.equal(await js("lastMessage('share').enabled"),true)
  await js("tap('run')")
  assert.equal(await js("lastMessage('share').enabled"),false)
  await js(hide+"InkLab.receive({type:'pause'});"+show)
  assert.equal(await running(),false)
  await js("chooseExperiment('相机光谱');tap('run');"+hide)
  await js("performance.now=()=>1000000")
  await delay(220)
  assert.equal(await running(),true)
  await js("delete performance.now;InkLab.receive({..."+spectral+",run:lastMessage('start').run})")
  await delay(220)
  assert.equal(await running(),true)
  await js("InkLab.receive({...configure,sources:['spectroscopy']});"+show)
  assert.equal(await running(),false)
  assert.equal(await js("lastMessage('start').run===lastMessage('stop').run"),true)
  assert.equal(await js("el('insert').disabled"),false)
  // A host cannot grant this lifecycle exception to an existing run.
  await js("tap('run');"+foreground+hide+"InkLab.receive({..."+spectral+",run:lastMessage('start').run});"+show)
  assert.equal(await running(),false)
  await js("chooseExperiment('陀螺仪');tap('run');"+hide+show)
  assert.equal(await running(),false)
  await js("chooseExperiment('相机测量');tap('run');"+hide+"window.dispatchEvent(new Event('pagehide'));"+show)
  assert.equal(await js("lastMessage('start').run===lastMessage('stop').run"),true)
  await js("window.dispatchEvent(new PageTransitionEvent('pageshow',{persisted:true}))")
  assert.equal(await running(),false)
  console.log('PASS optical Activity visibility, timeout ownership, measurement revocation and fresh presentation consent')
  console.log('PASS spectrum field validation, channel means, calibration, reverse dispersion, stop and insertion')
  console.log('PASS local file replay, unit conversion, raw chart, cancellation, replacement and no sensor activation')
  console.log('PASS output files stay silent, static preview is labelled, depth drops missing distances')
  console.log('PASS optical consent, RGB and HSV channels, exposure normalization, missing metadata, host stop and revocation')
  console.log('PASS sensor metadata, missing values, gauge geometry, angle, displayed units and chart insertion')
}
