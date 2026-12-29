// Local file interchange. Imported text never becomes HTML or executable code.
(function (host, make) {
  'use strict'
  if (typeof module === 'object' && module.exports) module.exports=make(require('./signals.js'),require('./format.js'))
  else host.InkFiles=make(host.InkSignals,host.InkExperiments)
})(typeof window!=='undefined'?window:this, function(S,experiments) {
  'use strict'
  const encode = text => new TextEncoder().encode(text)
  const nameOf = (name,unit) => name+(unit?' ['+unit+']':'')
  const fileTitle = name => S.safe(name.replace(/\.[a-z0-9]+$/i,''),80,'Experiment')
  const invalid = () => { throw new Error('invalid') }
  const validate = d => {
    if(!S.valid(d)) return invalid()
    return {title:S.safe(d.title,80,'Experiment'),xName:S.safe(d.xName,32,'x'),xUnit:S.safe(d.xUnit,16),
      x:d.x,channels:d.channels.map(c=>({name:S.safe(c.name,32,'y'),unit:S.safe(c.unit,16),values:c.values})),metrics:[]}
  }

  // Local recording replay accepts synchronized physical sources with explicit
  // units. A chart from a presentation or the sample gallery is not an input.
  const inputScales=new Map([
    ['acceleration',{'m/s²':1,'m/s^2':1,'m/s2':1,g:9.80665}],
    ['linear',{'m/s²':1,'m/s^2':1,'m/s2':1,g:9.80665}],
    ['gravity',{'m/s²':1,'m/s^2':1,'m/s2':1,g:9.80665}],
    ['gyro',{'rad/s':1,'°/s':Math.PI/180,'deg/s':Math.PI/180}],
    ['magnetic',{'µT':1,'μT':1,uT:1,mT:1000,T:1e6}],
    ['depth',{m:1,cm:.01,mm:.001}],
    ['pressure',{hPa:1,Pa:.01,kPa:10,mbar:1}],
    ['light',{lx:1,lux:1}],
    ['proximity',{cm:1,mm:.1,m:100}],
    ['temperature',{'°C':1}],
    ['humidity',{'%':1}],
    ['audio',{'':1,'a.u.':1,FS:1}]
  ])
  const timeScale=new Map([['s',1],['ms',1e-3],['µs',1e-6],['μs',1e-6],['us',1e-6]])
  function recordingSources(s) {
    if(!s.sources.length||s.id==='sonar'||s.plan?.sensors.some(sensor=>sensor.columns.some(c=>c.detail)))return []
    if(s.sources.includes('bluetooth')){
      const metric=S.environment.find(item=>item.bleMetric===s.bleMetric)?.bleMetric
      return s.sources.length===1&&metric&&inputScales.has(metric)?[metric]:[]
    }
    if(s.sources.some(source=>!inputScales.has(source))||new Set(s.sources).size!==s.sources.length)return []
    if(s.sources.length>1&&s.sources.some(source=>source==='audio'||source==='depth'))return []
    return s.sources.reduce((n,source)=>n+(S.fields[source]||1),0)<=6?s.sources:[]
  }
  function recordingType(s) {
    return recordingSources(s).join('+')||null
  }
  // A synchronized recording shares one timestamp. Require canonical source
  // names in every column so acceleration, linear and gravity cannot be swapped
  // just because they share units. Column order in the file is immaterial.
  function recordingColumns(source) {
    return S.fields[source]===3?['X','Y','Z'].map(axis=>source+' '+axis):[source]
  }
  function synchronizedInputs(d,sources) {
    const labels=d.channels.map(c=>c.name.trim().replace(/\s+/g,' ').toLowerCase())
    const required=sources.map(recordingColumns)
    if(new Set(labels).size!==labels.length||required.reduce((n,names)=>n+names.length,0)!==labels.length)invalid()
    return required.map(names=>names.map(name=>{
      const index=labels.indexOf(name.toLowerCase())
      if(index<0)invalid()
      return index
    }))
  }
  // Raw vector recordings must identify all three axes. Column order is
  // independent of axis order. The derived norm in our four-column export
  // is ignored; experiments compute it again from the unrounded axes.
  function axes(d,source){
    const vector=S.fields[source]===3
    const cols=d.channels
    if(!vector)return cols.length===1?[0]:invalid()
    const labels=cols.map(c=>c.name.trim().toUpperCase())
    if(labels.length===4){
      const sum=labels.indexOf('Σ')
      if(sum<0||!Object.prototype.hasOwnProperty.call(inputScales.get(source),cols[sum].unit))invalid()
    }else if(labels.length!==3)invalid()
    const indices=['X','Y','Z'].map(name=>labels.findIndex(v=>v===name||v.endsWith(' '+name)))
    if(indices.includes(-1)||new Set(indices).size!==3)invalid()
    return indices
  }
  function recording(s,data){
    const sources=recordingSources(s),scale=timeScale.get(data.xUnit)
    if(!sources.length||!scale||!S.valid(data,60000)||data.x.length<2)invalid()
    const d=validate(data),audio=sources[0]==='audio'
    const groups=sources.length>1?synchronizedInputs(d,sources):[axes(d,sources[0])]
    const inputs=sources.map((source,index)=>{
      const indices=groups[index],units=inputScales.get(source)
      const factors=indices.map(i=>{
        const unit=d.channels[i].unit
        if(!Object.prototype.hasOwnProperty.call(units,unit))invalid()
        return units[unit]
      })
      return {source,key:s.sources[index],indices,factors}
    })
    const n=d.x.length,first=d.x[0]
    const duration=(d.x[n-1]-first)*scale
    if(duration<=0||duration>86400)invalid()
    const hz=(n-1)/duration,rate=audio?Math.round(hz):hz
    if(audio&&(![8000,16000,44100,48000].includes(rate)||(s.plan&&rate!==s.hints.rate)))invalid()
    let prev=-1
    for(let index=0;index<n;index++){
      const x=(d.x[index]-first)*scale
      if(x<=prev||!S.finite(x)||(audio&&Math.abs(x*rate-index)>.1))invalid()
      prev=x
      for(const {source,key,indices,factors} of inputs)for(let k=0;k<indices.length;k++){
        const v=d.channels[indices[k]].values[index]*factors[k]
        if(key==='bluetooth'){
          if(!S.validEnvironmentReading(source,v))invalid()
          continue
        }
        if(!S.finite(v)||((source==='pressure'||source==='depth')&&v<=0)||
          ((source==='proximity'||source==='light')&&v<0)||(audio&&Math.abs(v)>1)||
          (source==='humidity'&&(v<0||v>100)))invalid()
      }
    }
    const columns=inputs.flatMap(input=>input.indices.map(i=>nameOf(d.channels[i].name,d.channels[i].unit)))
    return {source:sources.join('+'),rate,duration,n,columns,feed(engine,start,end){
      if(audio)return engine.audio(start/rate,rate,d.channels[0].values.slice(start,end))
      for(const {key,indices,factors} of inputs){
        const rows=[]
        for(let i=start;i<end;i++)rows.push([(d.x[i]-first)*scale,...indices.map((j,k)=>d.channels[j].values[i]*factors[k])])
        if(engine.ingest(key,rows)!==end-start)invalid()
      }
      return end-start
    }}
  }

  function headings(d) {
    return [nameOf(d.xName,d.xUnit),...d.channels.map(c=>nameOf(c.name,c.unit))]
  }
  function csv(d) {
    const quote = t => '"'+(/^\s*[=+@-]/.test(t)?"'":'')+t.replace(/"/g,'""')+'"'
    const lines=[headings(d).map(quote).join(',')]
    for(let i=0;i<d.x.length;i++) lines.push([d.x[i],...d.channels.map(c=>c.values[i])].join(','))
    return '\ufeff'+lines.join('\r\n')+'\r\n'
  }
  function cells(line, separator) {
    const values=[]
    let cell='',quoted=false
    for(let i=0;i<line.length;i++) {
      const c=line[i]
      if(c==='"') {
        if(quoted && line[i+1]==='"') {cell+='"'; i++}
        else quoted=!quoted
      } else if (!quoted && c===separator) {values.push(cell.trim());cell=''}
      else cell+=c
      if(cell.length>256 || values.length>6) invalid()
    }
    if(quoted) invalid()
    values.push(cell.trim())
    return values
  }
  function readCsv(text,name) {
    const lines=text.replace(/^\ufeff/,'').split(/\r\n?|\n/).filter(line=>line.trim() && !/^\s*#/.test(line))
    if (!lines.length||lines.length>60001) invalid()
    const delim=lines[0].includes('\t')?'\t':lines[0].includes(';')?';':','
    const first=cells(lines[0],delim)
    if(first.length<2 || first.length>7) invalid()
    const number=t=>{
      const raw=delim===','?t:t.replace(',','.')
      return /^[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?$/.test(raw) ? Number(raw) : NaN
    }
    const noHeader=first.every(v=>S.finite(number(v)))
    if(!noHeader) lines.shift()
    const columns=first.map((value,i)=>{
      const parts=/^(.*?)(?:\s*[\[(]([^()[\]]*)[\])])?$/.exec(value)
      return {name:noHeader?(i?'y'+i:'x'):S.safe(parts[1],32,'y'),unit:noHeader?'':S.safe(parts[2],16),values:[]}
    })
    for(const line of lines) {
      const row=cells(line,delim).map(number)
      if(row.length!==columns.length || !row.every(S.finite)) invalid()
      row.forEach((value,i)=>columns[i].values.push(value))
    }
    return validate({title:fileTitle(name),xName:columns[0].name,xUnit:columns[0].unit,x:columns[0].values,channels:columns.slice(1)})
  }

  // Stored ZIP entries only. Fixed relative names, no external relationships or Excel formula fields.
  const crcTable=Uint32Array.from({length:256},(_,n)=>{
    for(let k=0;k<8;k++) n=(n>>>1)^((n&1)?0xedb88320:0)
    return n
  })
  function zip(files) {
    const pieces=[],central=[]
    let size=0
    const words=(...fields)=>{
      const result=[]
      for(const f of fields) for(let k=0;k<f[0];k++) result.push((f[1]>>>(8*k))&255)
      return Uint8Array.from(result)
    }
    for(const [path,content] of Object.entries(files)){
      if(!/^[A-Za-z0-9_.\[\]\/-]+$/.test(path) || path.startsWith('/') || path.includes('..')) invalid()
      const data=encode(content), name=encode(path)
      let crc=0xffffffff
      for(const b of data) crc=(crc>>>8)^crcTable[(crc^b)&255]
      const common=words([2,20],[2,0x800],[2,0],[2,0],[2,33],[4,crc^0xffffffff],[4,data.length],[4,data.length],[2,name.length],[2,0])
      const local=words([4,0x04034b50])
      pieces.push(local,common,name,data)
      central.push(words([4,0x02014b50],[2,20]),common,words([2,0],[2,0],[2,0],[4,0],[4,size]),name)
      size+=local.length+common.length+name.length+data.length
      if(size>8388608) throw new Error('size')
    }
    const count=Object.keys(files).length, csize=central.reduce((a,b)=>a+b.length,0)
    const bytes=new Uint8Array(size+csize+22)
    let offset=0
    for(const part of [...pieces,...central,words([4,0x06054b50],[2,0],[2,0],[2,count],[2,count],[4,csize],[4,size],[2,0])]) {
      bytes.set(part,offset);offset+=part.length
    }
    return bytes
  }
  function base64(bytes) {
    let s=''
    for(let i=0;i<bytes.length;i+=24576) s+=btoa(String.fromCharCode(...bytes.subarray(i,i+24576)))
    return s
  }
  const escape = text => text.replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;').replace(/"/g,'&quot;')
  function xlsx(d) {
    const stem='http://schemas.openxmlformats.org/',doc=stem+'officeDocument/2006/relationships'
    const rel=(type,path)=>'<Relationships xmlns="'+stem+'package/2006/relationships"><Relationship Id="rId1" Type="'+doc+'/'+type+'" Target="'+path+'"/></Relationships>'
    const sheet=stem+'spreadsheetml/2006/main'
    const rows=['<row>'+headings(d).map(v=>'<c t="inlineStr"><is><t>'+escape(v)+'</t></is></c>').join('')+'</row>']
    let budget=0
    for(let i=0;i<d.x.length;i++) {
      const row='<row>'+[d.x[i],...d.channels.map(c=>c.values[i])].map(v=>'<c><v>'+v+'</v></c>').join('')+'</row>'
      budget+=row.length
      if (budget>8300000) throw new Error('size')
      rows.push(row)
    }
    return zip({
      '[Content_Types].xml':'<Types xmlns="'+stem+'package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/></Types>',
      '_rels/.rels':rel('officeDocument','xl/workbook.xml'),
      'xl/workbook.xml':'<workbook xmlns="'+sheet+'" xmlns:r="'+doc+'"><sheets><sheet name="Lab" sheetId="1" r:id="rId1"/></sheets></workbook>',
      'xl/_rels/workbook.xml.rels':rel('worksheet','worksheets/sheet1.xml'),
      'xl/worksheets/sheet1.xml':'<worksheet xmlns="'+sheet+'"><sheetData>'+rows.join('')+'</sheetData></worksheet>'
    })
  }
  function read(text,name,locale='') {
    if(typeof text!=='string'||!text||text.length>4194304 || encode(text).length>4194304) invalid()
    if(/\.(xml|phyphox)$/i.test(name)) return experiments.parse(text,locale)
    if(/\.csv$/i.test(name)) return {data:readCsv(text,name)}
    if(!/\.json$/i.test(name)) invalid()
    return {data:validate(JSON.parse(text.replace(/^\ufeff/,'')))}
  }
  function write(input,ext) {
    const d=validate(input)
    const result={type:'export',name:S.safe(d.title,64,'Lab').replace(/[\\/:*?"<>|]/g,'_')+'.'+ext}
    if(ext==='phyphox') result.content=experiments.chartXml(d)
    else if(ext==='csv') result.content=csv(d)
    else if(ext==='json') result.content=JSON.stringify(d)
    else if(ext==='xlsx') result.base64=base64(xlsx(d))
    else if(ext==='zip') result.base64=base64(zip({'data.csv':csv(d),'chart.json':JSON.stringify(d)}))
    else invalid()
    if(result.content && encode(result.content).length>8388608) throw new Error('size')
    return result
  }

  return {read,write,validate,recordingSources,recordingColumns,recordingType,recording,csv,readCsv,xlsx,zip,readExperiment:experiments.parse}
})
