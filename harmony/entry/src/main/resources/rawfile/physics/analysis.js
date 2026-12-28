// Bounded numeric interpreter for the local, declarative experiment format.
// The only operations an imported file can name are in the tables in this module.
(function (host, make) {
  'use strict'
  if (typeof module === 'object' && module.exports) module.exports = make(require('./signals.js'))
  else host.InkAnalysis = make(host.InkSignals)
})(typeof window !== 'undefined' ? window : this, function (S) {
  'use strict'
  // Two seconds of 48 kHz PCM may be needed for analysis. The preview, saved
  // dataset and network frame have separate, smaller limits.
  const cap = 96000
  const last = a => a[a.length - 1]
  const fail = (reason = 'invalid') => { throw new Error(reason) }
  const number = /^(\d+(?:\.\d*)?|\.\d+)(?:e[+-]?\d+)?/i
  const round = x => Math.sign(x) * Math.round(Math.abs(x))
  const unary = new Map(['sqrt','sin','cos','tan','asin','acos','atan','sinh','cosh','tanh',
    'exp','log','abs','sign','ceil','floor'].map(k => [k,Math[k]]))
  unary.set('round',round)
  unary.set('heaviside',x => Number.isNaN(x) ? NaN : Number(x >= 0))
  const binary = new Map([['atan2',Math.atan2],['min',Math.min],['max',Math.max],['+', (a,b) => a+b],
    ['-',(a,b) => a-b],['*',(a,b) => a*b],['/',(a,b) => a/b],['%',(a,b) => a%b],['^',Math.pow]])
  const binding = new Map([['+',1],['-',1],['*',2],['/',2],['%',2],['^',4]])

  // Compile once to a postfix stack. A single [n] reads the last value, [n_] walks
  // the matching buffer. Code size, expression nesting and total operations are bounded.
  function expression(text, count) {
    if (typeof text !== 'string' || !text.trim() || text.length > 1024 || !Number.isInteger(count) || count < 0 || count > 32) fail()
    let at = 0
    const code = [], vectors = new Set(), used = new Set()
    function skip() { while (at < text.length && /\s/.test(text[at])) at++ }
    function next(c) { skip(); if (text[at] === c) { at++; return true } return false }
    function expect(c) { if (!next(c)) fail() }
    function emit(op) { if (code.length >= 192) fail('budget'); code.push(op) }
    function parse(min = 1, depth = 0) {
      if (depth >= 32) fail('budget')
      skip()
      if (next('(')) {
        parse(1,depth+1); expect(')')
      } else if (next('-')) {
        parse(3,depth+1); emit({one:x => -x})
      } else if (next('+')) {
        parse(3,depth+1)
      } else {
        const rest = text.slice(at)
        let m
        if ((m = number.exec(rest))) {
          const n = Number(m[0])
          if (!Number.isFinite(n)) fail()
          at += m[0].length
          emit({n})
        } else if ((m = /^\[([1-9]\d?)(_?)\]/.exec(rest))) {
          const i = Number(m[1])-1, vector = !!m[2]
          if (i >= count) fail()
          at += m[0].length
          used.add(i)
          if (vector) vectors.add(i)
          emit({i,vector})
        } else if ((m = /^[a-z][a-z0-9]*/i.exec(rest))) {
          const key = m[0].toLowerCase()
          at += m[0].length
          if (!unary.has(key) && !binary.has(key)) fail('unsupported')
          expect('(')
          parse(1,depth+1)
          if (binary.has(key)) {
            expect(','); parse(1,depth+1); emit({two:binary.get(key)})
          } else emit({one:unary.get(key)})
          expect(')')
        } else fail()
      }
      for (;;) {
        skip()
        const op = text[at], b = binding.get(op)
        if (b === undefined || b < min) break
        at++
        parse(op === '^' ? b : b+1,depth+1)
        emit({two:binary.get(op)})
      }
    }
    parse(); skip()
    if (at !== text.length) fail()
    return (args, debit = meter()) => {
      let len = vectors.size ? cap : 1
      for (const i of used) {
        const v = args[i]
        if (!v || !v.length) return []
        if (v.length > cap) fail('budget')
        if (vectors.has(i)) len = Math.min(len,v.length)
      }
      debit(len * code.length)
      const stack = new Float64Array(code.length), out = new Array(len)
      for (let j = 0; j < len; j++) {
        let sp = 0
        for (const op of code) {
          if (op.one) stack[sp-1] = op.one(stack[sp-1])
          else if (op.two) { const b = stack[--sp]; stack[sp-1] = op.two(stack[sp-1],b) }
          else if (op.i !== undefined) {
            const v = args[op.i]; stack[sp++] = op.vector ? v[j] : last(v)
          } else stack[sp++] = op.n
        }
        out[j] = stack[0]
      }
      return out
    }
  }

  function meter(max = 4000000) {
    return cost => {
      if (!Number.isFinite(cost) || cost < 0 || (max -= cost) < 0) fail('budget')
    }
  }

  const emptyPair = () => [[],[]]
  const parameter = (v,fallback) => v == null ? fallback : last(v)
  const at = (v,i) => v[Math.min(i,v.length-1)]
  function dimensions(length, debit) {
    if (!Number.isFinite(length) || length < 0) return 0
    if (length > cap) fail('budget')
    debit(Math.floor(length))
    return Math.floor(length)
  }
  function elementwise(args, op, debit) {
    if (!args.length || args.some(x => !x.length)) return []
    const len = Math.max(...args.map(x => x.length))
    debit(len * args.length)
    const result = new Array(len)
    for (let i = 0; i < len; i++) {
      let value = at(args[0],i)
      for (let j = 1; j < args.length; j++) value = op(value,at(args[j],i))
      result[i] = value
    }
    return result
  }
  function gcd(a,b) {
    a = Math.abs(Math.trunc(a)); b = Math.abs(Math.trunc(b))
    if (!Number.isSafeInteger(a) || !Number.isSafeInteger(b)) return NaN
    while (b) { const t = a % b; a = b; b = t }
    return a
  }
  // Real and imaginary parts have an identical mathematical convention for all
  // lengths. Non-powers of two use a zero-padded chirp convolution, never a
  // quadratic loop over arbitrary file-supplied lengths.
  function fourier(r, i, inverse, norm, debit) {
    const n = r.length
    if (!n || (i && i.length !== n)) return emptyPair()
    let re, im
    if ((n & (n-1)) === 0) {
      debit(n * (2+Math.log2(n)))
      re = Float64Array.from(r); im = i ? Float64Array.from(i) : new Float64Array(n)
      S.fft(re,im,inverse)
      if (inverse) for (let k = 0; k < n; k++) { re[k] *= n; im[k] *= n }
    } else {
      let m = 1
      while (m < 2*n-1) m *= 2
      debit(3*m*(2+Math.log2(m)) + 8*n)
      const ar = new Float64Array(m), ai = new Float64Array(m)
      const br = new Float64Array(m), bi = new Float64Array(m)
      const phase = k => (inverse ? 1 : -1)*Math.PI*(k*k % (2*n))/n
      for (let k = 0; k < n; k++) {
        const c = Math.cos(phase(k)), s = Math.sin(phase(k)), v = i ? i[k] : 0
        ar[k] = c*r[k]-s*v; ai[k] = s*r[k]+c*v
        br[k] = c; bi[k] = -s
        if (k) { br[m-k] = c; bi[m-k] = -s }
      }
      S.fft(ar,ai); S.fft(br,bi)
      for (let k = 0; k < m; k++) {
        const a = ar[k]*br[k]-ai[k]*bi[k]
        ai[k] = ar[k]*bi[k]+ai[k]*br[k]; ar[k] = a
      }
      S.fft(ar,ai,true)
      re = ar.subarray(0,n); im = ai.subarray(0,n)
      for (let k = 0; k < n; k++) {
        const c = Math.cos(phase(k)), s = Math.sin(phase(k)), a = re[k]
        re[k] = a*c-im[k]*s; im[k] = a*s+im[k]*c
      }
    }
    const scale = norm === 'ortho' ? 1/Math.sqrt(n) : norm === (inverse ? 'backward' : 'forward') ? 1/n : 1
    return [Array.from(re,v => v*scale),Array.from(im,v => v*scale)]
  }
  function correlate(a, b, debit) {
    const n = a.length, m = b && b.length
    if (!n || (b && (!m || m === n))) return []
    if (b && m > n) return correlate(b,a,debit)
    let size = 1
    while (size < (b ? n+m-1 : 2*n)) size *= 2
    debit((b ? 3 : 2)*size*(1+Math.log2(size)))
    const ar = new Float64Array(size), ai = new Float64Array(size)
    ar.set(a); S.fft(ar,ai)
    if (b) {
      const br = new Float64Array(size), bi = new Float64Array(size)
      br.set(b); S.fft(br,bi)
      for (let i = 0; i < size; i++) {
        const real = ar[i]*br[i]+ai[i]*bi[i]
        ai[i] = ai[i]*br[i]-ar[i]*bi[i]; ar[i] = real
      }
    } else {
      for (let i = 0; i < size; i++) { ar[i] = ar[i]*ar[i]+ai[i]*ai[i]; ai[i] = 0 }
    }
    S.fft(ar,ai,true)
    return Array.from({length:b ? n-m : n},(_,i) => b ? ar[i] : ar[i]/(n-i))
  }
  function extremes([y,x,threshold], multiple, minimum) {
    const result = [], locations = [], cut = threshold && threshold.length ? last(threshold) : 0
    let best = -1
    const save = () => {
      if (best < 0 && multiple) return
      result.push(best < 0 ? NaN : y[best])
      locations.push(best < 0 ? NaN : x ? x[best] : best)
      best = -1
    }
    for (let j = 0; j < y.length; j++) {
      if (!Number.isFinite(y[j])) continue
      if (multiple && (minimum ? y[j] > cut : y[j] < cut)) { save(); continue }
      if (best < 0 || (minimum ? y[j] < y[best] : y[j] > y[best])) best = j
    }
    save()
    return [result,locations]
  }
  function binning([values,start,step], debit) {
    const x0 = start && start.length ? last(start) : 0, dx = step && step.length ? last(step) : 1
    if (!Number.isFinite(dx) || dx <= 0 || !Number.isFinite(x0)) return emptyPair()
    let lo = Infinity, hi = -Infinity
    const ids = []
    for (const v of values) {
      if (!Number.isFinite(v)) continue
      const index = Math.floor((v-x0)/dx)
      if (!Number.isSafeInteger(index)) fail('budget')
      ids.push(index)
      lo = Math.min(lo,index); hi = Math.max(hi,index)
    }
    if (!ids.length) return emptyPair()
    const len = dimensions(hi-lo+1,debit)
    const counts = new Array(len).fill(0)
    for (const j of ids) counts[j-lo]++
    return [Array.from({length:len},(_,i) => x0+(i+lo)*dx),counts]
  }
  function movingAverage(data, width, drop) {
    if (!Number.isFinite(width) || width < 0) return []
    width = Math.floor(width)
    let count = 0, sum = 0
    const out = []
    for (let i = 0; i < data.length; i++) {
      if (Number.isFinite(data[i])) { count++; sum += data[i] }
      const gone = data[i-width-1]
      if (Number.isFinite(gone)) { count--; sum -= gone }
      if (!drop || i >= width) out.push(count ? sum/count : NaN)
    }
    return out
  }
  function gaussian(data,sigma,debit) {
    if (!(sigma > 0) || !Number.isFinite(sigma)) fail()
    const extent = Math.min(data.length, Math.ceil(3*sigma))
    debit(data.length*(1+2*extent))
    const w = Array.from({length:extent+1},(_,k) => Math.exp(-.5*k*k/(sigma*sigma)))
    return data.map((v,i) => {
      let sum = 0, weight = 0
      for (let j = Math.max(0,i-extent); j <= Math.min(data.length-1,i+extent); j++) {
        if (!Number.isFinite(data[j])) continue
        const k = w[Math.abs(i-j)]; weight += k; sum += data[j]*k
      }
      return weight ? sum/weight : NaN
    })
  }
  function average(data) {
    let mean = 0, sumsq = 0, count = 0
    for (const v of data) {
      if (!Number.isFinite(v)) continue
      const d = v-mean
      mean += d / ++count; sumsq += d*(v-mean)
    }
    return [[count ? mean : NaN],[count > 1 ? Math.sqrt(Math.max(0,sumsq/(count-1))) : NaN]]
  }

  function interpolate([x,y,xi],method) {
    if (!x.length || x.length !== y.length) return []
    if (x.some((v,i) => !Number.isFinite(v) || (i && v <= x[i-1])) ||
        xi.some((v,i) => !Number.isFinite(v) || (i && v < xi[i-1]))) return []
    let j = 0
    return xi.map(u => {
      if (u <= x[0]) return y[0]
      if (u >= last(x)) return last(y)
      while (j+1 < x.length && x[j+1] <= u) j++
      if (x[j] === u || method === 'previous') return y[j]
      if (method === 'next') return y[j+1]
      const a = (u-x[j])/(x[j+1]-x[j])
      return method === 'nearest' ? y[a < .5 ? j : j+1] : y[j]*(1-a)+y[j+1]*a
    })
  }
  function conditional(a,b,opts) {
    return (opts.equal && a === b) || (opts.greater && a > b) || (opts.less && a < b)
  }
  function switchPoint([y,x,threshold],falling) {
    let armed = false
    const cut = threshold && threshold.length ? last(threshold) : 0
    for (let j = 0; j < y.length; j++) {
      if (falling ? y[j] < cut : y[j] > cut) {
        if (armed) return [x ? x[j] : j]
      } else armed = true
    }
    return [NaN]
  }
  function histogramReduce([factor,x,y],options,debit) {
    const f = last(factor)
    if (!Number.isFinite(f) || f <= 0) return emptyPair()
    const n = y ? Math.min(x.length,y.length) : x.length
    const size = Math.max(1, Math.round(f)), copies = Math.max(1,Math.round(1/f))
    const len = dimensions(Math.ceil(n/size)*copies, debit)
    const out = [new Array(len),new Array(y ? len : 0)]
    for (let i = 0; i < n; i += size) {
      let a = x[i], b = y ? y[i] : 0
      const stop = Math.min(n,i+size)
      for (let j = i+1; j < stop; j++) {
        if (options.averageX) a += x[j]
        if (y && (options.averageY || options.sumY)) b += y[j]
      }
      if (options.averageX) a /= stop-i
      if (options.averageY) b /= stop-i
      for (let j = 0; j < copies; j++) {
        out[0][i/size*copies+j] = a
        if (y) out[1][i/size*copies+j] = b
      }
    }
    return out
  }
  // Event positions refer to the original stream, even when calls split it in the
  // middle of a dead time or directly before a derivative crosses the threshold.
  function eventDetector(mode) {
    if (!/^(above|below)(?:Absolute|Derivative(?:Absolute)?)?$/.test(mode)) fail()
    const derivative = mode.includes('Derivative'), absolute = mode.endsWith('Absolute')
    const above = mode.startsWith('above')
    const scalar = (v,def=0) => v?.length ? last(v) : def
    return ([samples,threshold,distance,index,skip,previous]) => {
      const level = scalar(threshold), gap = Math.max(0,Math.trunc(scalar(distance)))
      const start = Math.trunc(scalar(index))
      let left = Math.max(0,Math.trunc(scalar(skip))), before = scalar(previous,NaN)
      if (![scalar(distance),scalar(skip),gap,left,start,start+samples.length].every(Number.isFinite) ||
          ![gap,left,start,start+samples.length].every(Number.isSafeInteger)) return [[],[],[],[]]
      const events = []
      for (let i = 0; i < samples.length; ++i) {
        let value = derivative ? samples[i]-before : samples[i]
        before = samples[i]
        if (left > 0) { --left; continue }
        if (absolute) value = Math.abs(value)
        if (above ? value > level : value < level) {
          events.push(start+i)
          left = gap
        }
      }
      return [events,[start+samples.length],[left],[before]]
    }
  }

  // Tri-cube weighted local quadratic fit in coordinates u = (x-xi)/width.
  // The two moving cursors bound the work to the non-zero part of the window.
  // Weighted centering before elimination keeps a large measurement offset out
  // of the slope and curvature; the returned coefficients use the original unit.
  function loess([x,y,width,positions],debit) {
    const span = last(width), rows = [[],[],[]]
    const ordered = v => v.every((n,i) => Number.isFinite(n) && (!i || n >= v[i-1]))
    if (!(span > 0 && Number.isFinite(span)) || !ordered(x) || !ordered(positions)) return rows
    const length = Math.min(x.length,y.length)
    let left = 0, right = 0
    for (const at of positions) {
      while (left < length && x[left]-at <= -span) left++
      right = Math.max(left,right)
      while (right < length && x[right]-at < span) right++
      debit(6+24*(right-left))
      let weight = 0, mu = 0, mv = 0, my = 0, uu = 0, uv = 0, vv = 0, uy = 0, vy = 0
      for (let j = left; j < right; j++) {
        if (!Number.isFinite(y[j])) continue
        const u = (x[j]-at)/span, v = u*u, w = (1-v*Math.abs(u))**3
        if (!(w > 0)) continue
        const du = u-mu, dv = v-mv, dy = y[j]-my
        const fraction = w/(weight+w), mass = fraction*weight
        mu += fraction*du
        mv += fraction*dv
        my += fraction*dy
        weight += w
        uu += mass*du*du
        uv += mass*du*dv
        vv += mass*dv*dv
        uy += mass*du*dy
        vy += mass*dv*dy
      }
      const residual = vv-uv*(uv/uu)
      const fullRank = uu > 0 && residual > 32*Number.EPSILON*vv
      const square = fullRank ? (vy-uv*(uy/uu))/residual : NaN
      const linear = (uy-uv*square)/uu
      rows[0].push(my-linear*mu-square*mv)
      rows[1].push(linear/span)
      rows[2].push(square/span/span)
    }
    return rows
  }

  const arith = new Map([
    ['add',['summand','summand','sum',binary.get('+')]],
    ['subtract',['minuend','subtrahend','difference',binary.get('-')]],
    ['multiply',['factor','factor','product',binary.get('*')]],
    ['divide',['dividend','divisor','quotient',binary.get('/')]],
    ['power',['base','exponent','power',Math.pow]],
    ['atan2',['y','x','atan2',Math.atan2]],
    ['gcd',['value','value','gcd',gcd]],
    ['lcm',['value','value','lcm',(a,b) => a === 0 || b === 0 ? 0 : Math.abs(Math.trunc(a)/gcd(a,b)*Math.trunc(b))]]
  ])

  // Positional defaults are used only for unlabelled slots. A missing optional
  // input is distinct from a connected, empty buffer and a literal zero.
  function assign(names,slots,required) {
    const indices = Array(slots.length).fill(-1)
    names.forEach((name,j) => {
      const i = name ? slots.indexOf(name) : indices.indexOf(-1)
      if (i < 0 || indices[i] >= 0) fail()
      indices[i] = j
    })
    if (indices.slice(0,required).includes(-1)) fail()
    return indices
  }
  function ordered(names,slots) {
    const indices = assign(names,slots,0)
    return names.map((_,i) => indices.indexOf(i))
  }
  function compile(kind, inputs, outputs, options = {}) {
    if (!inputs.every(v => typeof v === 'string') || !outputs.every(v => typeof v === 'string') ||
        inputs.length > 32 || !outputs.length || outputs.length > 32) fail()
    let execute, outputSlots = ['out'], mapInputs = a => a
    const endpoints = (names,minimum=names.length) => {
      const indices = assign(inputs,names,minimum)
      mapInputs = a => indices.map(i => i < 0 ? undefined : a[i])
    }
    const repeated = (name,min=1,max=32) => {
      if (inputs.length < min || inputs.length > max || inputs.some(v => v && v !== name)) fail()
    }
    const parallel = (count,name='out') => {
      if (outputs.length > count || outputs.some(v => v && v !== name)) fail()
      outputSlots = null
    }
    if (kind === 'formula') {
      repeated('in',0)
      const compute = expression(options.formula,inputs.length)
      execute = (args,debit) => [compute(args,debit)]
    } else if (arith.has(kind)) {
      const [first,rest,out,op] = arith.get(kind)
      if (inputs.length < 2 || (['power','atan2'].includes(kind) && inputs.length !== 2)) fail()
      let index = inputs.indexOf(first)
      if (index < 0) index = 0
      if (inputs.some((v,j) => v && v !== (j === index ? first : rest))) fail()
      outputSlots = [out]
      execute = (a,d) => {
        if (kind === 'gcd' || kind === 'lcm') d(Math.max(...a.map(v=>v.length))*a.length*32)
        const result = elementwise(index ? [a[index],...a.filter((_,j) => j !== index)] : a,op,d)
        return [kind === 'atan2' && options.deg ? result.map(x => x*180/Math.PI) : result]
      }
    } else if (unary.has(kind)) {
      if (inputs.length !== 1 || !['','value','in','angle','x'].includes(inputs[0])) fail()
      if (options.floor && options.ceil) fail()
      outputSlots = [kind]
      const fn = kind !== 'round' ? unary.get(kind) : options.ceil ? Math.ceil : options.floor ? Math.floor : round
      const pre = options.deg && ['sin','cos','tan'].includes(kind) ? Math.PI/180 : 1
      const post = options.deg && ['asin','acos','atan'].includes(kind) ? 180/Math.PI : 1
      execute = ([v]) => [v.map(x => fn(pre*x)*post)]
    } else if (kind === 'average') {
      endpoints(['buffer']); outputSlots = ['average','stddev']
      execute = ([a]) => average(a)
    } else if (kind === 'binning') {
      endpoints(['in','x0','dx'],1); outputSlots = ['binStarts','binCounts']
      execute = binning
    } else if (kind === 'movingaverage') {
      endpoints(['data','width'],1); outputSlots = ['data']
      execute = ([v,w]) => [movingAverage(v,parameter(w,10),options.dropIncomplete)]
    } else if (['max','min','threshold'].includes(kind)) {
      endpoints(['y','x','threshold'],1)
      if (kind === 'threshold') {
        outputSlots = ['position']; execute = a => [switchPoint(a,options.falling)]
      } else {
        outputSlots = [kind,'position']; execute = a => extremes(a,options.multiple,kind === 'min')
      }
    } else if (kind === 'integrate' || kind === 'differentiate') {
      endpoints(['in'])
      execute = ([v]) => {
        let sum = 0
        return [kind === 'integrate' ? v.map(x => sum += x) : v.slice(1).map((x,i) => x-v[i])]
      }
    } else if (kind === 'gausssmooth') {
      endpoints(['in'])
      execute = ([v],d) => [gaussian(v,options.sigma ?? 3,d)]
    } else if (kind === 'loess') {
      endpoints(['x','y','d','xi'])
      outputSlots = ['yi0','yi1','yi2']
      execute = loess
    } else if (kind === 'interpolate') {
      endpoints(['x','y','xi'])
      if (!['nearest','previous','next','linear'].includes(options.method ?? 'linear')) fail()
      execute = a => [interpolate(a,options.method)]
    } else if (['fft','ifft','dft','idft'].includes(kind)) {
      endpoints(['re','im'],1); outputSlots = ['re','im']
      const norm = options.normalization ?? 'backward'
      if (!['forward','backward','none','ortho'].includes(norm)) fail()
      execute = ([re,im],d) => fourier(re,im,kind.startsWith('i'),norm,d)
    } else if (kind === 'autocorrelation') {
      endpoints(['y','x','minX','maxX'],1); outputSlots = ['y','x']
      execute = ([y,x,low,high],d) => {
        const ac = correlate(y,null,d), result = emptyPair()
        const lo = parameter(low,-Infinity), hi = parameter(high,Infinity)
        for (let i = 0; i < ac.length; i++) {
          const lag = x ? x[i]-x[0] : i
          if (lo <= lag && lag <= hi) { result[0].push(ac[i]); result[1].push(lag) }
        }
        return result
      }
    } else if (kind === 'crosscorrelation') {
      repeated('in',2,2); execute = ([a,b],d) => [correlate(a,b,d)]
    } else if (kind === 'butterworth') {
      endpoints(['y','x','n','cutoff','cutoffLow'],4)
      outputSlots = ['filtered']
      execute = ([y,x,n,c,low]) => {
        const order = last(n), cutoff = last(c), lower = parameter(low,0)
        if (!(cutoff > lower && lower >= 0) || x.length !== y.length || !(order > 0)) return [[]]
        return [y.map((value,j) => {
          const freq = Math.abs(x[j])
          if (lower && !freq) return 0
          const omega = lower ? Math.abs((freq*freq-cutoff*lower)/(freq*(cutoff-lower))) : freq/cutoff
          return value/Math.sqrt(1+Math.pow(omega,2*order))
        })]
      }
    } else if (kind === 'eventstream') {
      endpoints(['data','threshold','distance','index','skip','last'],1)
      outputSlots = ['events','index','skip','last']
      execute = eventDetector(options.mode ?? 'above')
    } else if (kind === 'count') {
      endpoints(['buffer']); outputSlots = ['count']; execute = ([v]) => [[v.length]]
    } else if (kind === 'first') {
      endpoints(['value']); outputSlots = ['first']; execute = ([v]) => [v.slice(0,1)]
    } else if (kind === 'append') {
      repeated('in'); execute = (a,d,len) => {
        const out = []
        for (let j = a.length-1; j >= 0 && out.length < len; j--) {
          for (let i = a[j].length-1; i >= 0 && out.length < len; i--) out.push(a[j][i])
        }
        return [out.reverse()]
      }
    } else if (kind === 'split') {
      endpoints(['data','index','overlap'],1); outputSlots = ['out1','out2']
      execute = ([v,index,overlap]) => {
        const i = index && index.length ? last(index) : v.length, j = overlap && overlap.length ? last(overlap) : 0
        if (!Number.isFinite(i) || !Number.isFinite(j)) return emptyPair()
        const cut = S.clamp(Math.trunc(i),0,v.length)
        return [v.slice(0,cut),v.slice(Math.max(0,cut-Math.max(0,Math.trunc(j))))]
      }
    } else if (kind === 'reduce') {
      endpoints(['factor','x','y'],2); outputSlots = ['x','y']
      execute = (a,d) => histogramReduce(a,options,d)
    } else if (kind === 'match' || kind === 'sort') {
      repeated('in'); parallel(inputs.length)
      execute = (a,d) => {
        const count = Math.min(...a.map(v => v.length))
        let indices = Array.from({length:count},(_,k) => k)
        if (kind === 'match') indices = indices.filter(k => a.every(v => Number.isFinite(v[k])))
        else {
          d(count*(1+Math.log2(count+1)))
          indices.sort((i,j) => {
            const x = a[0][i], y = a[0][j]
            return (options.descending ? -1 : 1)*(Number.isNaN(x) ? Number(!Number.isNaN(y)) : Number.isNaN(y) ? -1 : x-y)
          })
        }
        return a.map(v => indices.map(i => v[i]))
      }
    } else if (kind === 'subrange') {
      const positions = [], limits = new Map()
      inputs.forEach((name,j) => {
        if (!name || name === 'in') positions.push(j)
        else if (['from','to','length'].includes(name) && !limits.has(name)) limits.set(name,j)
        else fail()
      })
      parallel(positions.length)
      execute = a => {
        const option = (k,def) => { const v = a[limits.get(k)]; return v && v.length ? Math.trunc(last(v)) : def }
        const start = Math.max(0,option('from',0))
        const end = limits.has('length') ? start+option('length',cap) : option('to',cap)
        return positions.map(i => Number.isFinite(start) && Number.isFinite(end) && end > start ? a[i].slice(start,end) : [])
      }
    } else if (kind === 'rangefilter') {
      const columns = []
      inputs.forEach((slot,i) => {
        if (!slot || slot === 'in') columns.push({i})
        else if ((slot === 'min' || slot === 'max') && columns.length && last(columns)[slot] === undefined) last(columns)[slot] = i
        else fail()
      })
      parallel(columns.length)
      execute = a => {
        const count = Math.min(...columns.map(c => a[c.i].length))
        const rows = []
        for (let i = 0; i < count; i++) if (columns.every(c => {
          const y = a[c.i][i]
          return Number.isFinite(y) && y >= parameter(a[c.min],-Infinity) && y <= parameter(a[c.max],Infinity)
        })) rows.push(i)
        return columns.map(c => rows.map(j => a[c.i][j]))
      }
    } else if (kind === 'ramp' || kind === 'const') {
      const ramp = kind === 'ramp'
      endpoints(ramp ? ['start','stop','length'] : ['value','length'],ramp ? 2 : 0)
      execute = (a,d,len) => {
        const n = dimensions(parameter(a[ramp ? 2 : 1],len),d)
        const start = parameter(a[0],0), end = ramp ? last(a[1]) : start
        if (!Number.isFinite(start) || !Number.isFinite(end)) return [[]]
        return [Array.from({length:n},(_,i) => i === 0 ? start : i === n-1 ? end : start+(end-start)*i/(n-1))]
      }
    } else if (kind === 'timer') {
      endpoints([]); outputSlots = ['out','offset1970']
      execute = (a,d,len,time,clock) => {
        const paused = clock?.paused ?? 0
        const offset = Number.isFinite(clock?.origin) ? [clock.origin+(options.linearTime ? 0 : paused)] : []
        return [[time+(options.linearTime ? paused : 0)],offset]
      }
    } else if (kind === 'if') {
      endpoints(['a','b','true','false'],2); outputSlots = ['result']
      execute = a => [conditional(last(a[0]),last(a[1]),options) ? a[2] : a[3]]
    } else fail('unsupported')
    const take = outputSlots ? ordered(outputs,outputSlots) : null
    return (args, debit = meter(), length = cap, time = 0, clock) => {
      if (args.length !== inputs.length || !Number.isInteger(length) || length < 1 || length > cap) fail()
      for (const a of args) {
        if (!Array.isArray(a) || a.length > cap) fail('budget')
        debit(a.length)
      }
      const result = execute(mapInputs(args),debit,length,time,clock)
      return take ? take.map(i => result[i]) : result.slice(0,outputs.length)
    }
  }
  return { cap, compile, expression, meter }
})
