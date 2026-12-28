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

export async function checkLabViews(js,screenshot,resize) {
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
  console.log('PASS sensor metadata, missing values, gauge geometry, angle, displayed units and chart insertion')
}
