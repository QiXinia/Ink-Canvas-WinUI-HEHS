// End-to-end drawing and measurement checks in the isolated lab WebView.
import assert from 'node:assert/strict'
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
  await js("tap('slice');tap('insert')")
  assert.deepEqual(await js("lastMessage('insert').dataset.channels"),[{name:'幅度',unit:'mV',values:[2,5,42,90,100,30,10,1]}])
  assert.equal(await js("'heatmap' in lastMessage('insert').frame || 'heatmap' in lastMessage('insert').dataset"),false)
  assert.match(await js("lastMessage('insert').frame.title"),/2 s/)
  await resize(1080,690);await key('0')
  assert.match(await label(),/时间 4 s.*频率 400 Hz.*幅度 100 mV/)
  await screenshot('tablet-spectrum-history')
  console.log('PASS heat-map palette, ring alignment, touch, keyboard, row selection and local-only matrix')
  console.log('PASS sensor metadata, missing values, gauge geometry, angle, displayed units and chart insertion')
}
