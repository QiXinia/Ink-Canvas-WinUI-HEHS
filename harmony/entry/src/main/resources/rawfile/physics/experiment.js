// Local file interchange. Imported text never becomes HTML or executable code.
(function (host, make) {
  'use strict'
  if (typeof module === 'object' && module.exports) module.exports=make(require('./signals.js'))
  else host.InkFiles=make(host.InkSignals)
})(typeof window!=='undefined'?window:this, function(S) {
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
  function read(text,name) {
    if(typeof text!=='string'||!text||text.length>4194304 || encode(text).length>4194304) invalid()
    if(/\.(xml|phyphox)$/i.test(name)) return readExperiment(text)
    if(/\.csv$/i.test(name)) return {data:readCsv(text,name)}
    if(!/\.json$/i.test(name)) invalid()
    return {data:validate(JSON.parse(text.replace(/^\ufeff/,'')))}
  }
  function write(input,ext) {
    const d=validate(input)
    const result={type:'export',name:S.safe(d.title,64,'Lab').replace(/[\\/:*?"<>|]/g,'_')+'.'+ext}
    if(ext==='csv') result.content=csv(d)
    else if(ext==='json') result.content=JSON.stringify(d)
    else if(ext==='xlsx') result.base64=base64(xlsx(d))
    else if(ext==='zip') result.base64=base64(zip({'data.csv':csv(d),'chart.json':JSON.stringify(d)}))
    else invalid()
    if(result.content && encode(result.content).length>8388608) throw new Error('size')
    return result
  }

  function readExperiment(xml) {
    if (/<\s*!(?:DOCTYPE|ENTITY)/i.test(xml) || typeof DOMParser==='undefined') invalid()
    const doc=new DOMParser().parseFromString(xml,'application/xml')
    const root=doc.documentElement
    if(root.nodeName!=='phyphox'||doc.getElementsByTagName('parsererror').length) invalid()
    if (root.querySelector('network,bluetooth,script,camera,depth,output:not(input *):not(analysis *)')) throw new Error('unsupported')
    const sensor=root.querySelector('input > sensor')
    const kind=sensor && sensor.getAttribute('type')
    const id=({accelerometer:'acceleration',linear_acceleration:'linear',gyroscope:'gyro',magnetic_field:'magnetic',
      pressure:'pressure',light:'light',gravity:'gravity',proximity:'proximity',temperature:'temperature',humidity:'humidity'})[kind]
    const spec=S.lookup(id)
    if(!spec||root.querySelector('analysis > *')||root.querySelectorAll('input > *').length!==1) throw new Error('unsupported')
    const title=S.safe((root.querySelector('title')||{}).textContent,80,spec.en)
    return {spec:Object.assign({},spec,{zh:title,en:title}),xml}
  }
  return {read,write,validate,csv,readCsv,xlsx,zip,readExperiment}
})
