<script setup lang="ts">
import {computed,ref,watch,onUnmounted} from 'vue'
import mark from '../../Desktop/Brand/mark.svg'
type Totals={active:number,manual:number,automatic:number,repeat:number}
type Feature={key:string,eligible:number,attempted:number,succeeded:number,repeated:number,failed:number}
type Report={today:string,days:number,versions:string[],snapshots:number,totals:Totals,trend:{day:string,totals:Totals}[],features:Feature[]}
const labels:Record<string,string>={
  'library.launch':'启动游戏','guide.read':'阅读攻略','hud.save':'保存 HUD 布局','hud.visible':'游戏内 HUD',
  'plugin.enable':'启用插件','capture.ready':'采集入档','training.read':'训练报告','backup.manual':'手动备份'
}
const series=[
  {key:'active',label:'有效使用',color:'#51e1c2'},
  {key:'manual',label:'主动完成',color:'#9199ff'},
  {key:'automatic',label:'自动辅助',color:'#ffb674'}
] as const
const offline=(window as Window & {demoReports?:Record<string,Report>}).demoReports
const source=ref('demo'), period=ref(7), version=ref(''), report=ref<Report>(), error=ref(false),busy=ref(true)
const selected=ref(-1), updated=ref(''), mode=ref(0), detail=ref('')
const hidden=ref(new Set<string>())
let request:AbortController|undefined
async function load(){
  request?.abort()
  const here=request=new AbortController()
  busy.value=true
  error.value=false
  selected.value=-1
  try{
    const query=new URLSearchParams({days:String(period.value)})
    if(version.value) query.set('version',version.value)
    if(offline){
      report.value=offline[query.toString()]
      if(!report.value)throw Error()
      return
    }
    const response=await fetch('/api/v1/'+source.value+'/overview?'+query,{signal:here.signal})
    if(response.status===401)window.dispatchEvent(new Event('signed-out'))
    if(!response.ok) throw Error()
    const data:Report=await response.json()
    if(request!==here)return
    report.value=data
    updated.value=new Date().toLocaleTimeString('zh-CN',{hour12:false})
  }catch{
    if(!here.signal.aborted) error.value=true
  }finally{if(request===here)busy.value=false}
}
watch([source,period],()=>version.value='')
watch([source,period,version],()=>{report.value=undefined;detail.value='';load()},{immediate:true})
onUnmounted(()=>request?.abort())
const pct=(n:number,d:number)=>d?(100*n/d).toFixed(1)+'%':'—'
const totals=computed(()=>report.value!.totals)
const split=computed(()=>{
  const {manual:m,automatic:a,active:t}=totals.value
  return [{name:'仅主动完成',n:t-a,color:'#9199ff'},{name:'两者都有',n:m+a-t,color:'#51e1c2'},{name:'仅自动辅助',n:t-m,color:'#ffb674'}]
})
const ring=computed(()=>{
  let angle=0
  return 'conic-gradient('+split.value.map(s=>{
    const start=angle
    angle+=s.n*360/totals.value.active
    return s.color+' '+start+'deg '+angle+'deg'
  }).join(',')+')'
})
const cap=computed(()=>Math.max(4,Math.ceil(Math.max(...report.value!.trend.map(d=>d.totals.active))/4/5)*20))
const x=(i:number)=>36+608*i/(period.value-1)
const y=(v:number)=>178-158*v/cap.value
function points(k:keyof Totals){return report.value!.trend.map((d,i)=>x(i)+','+y(d.totals[k])).join(' ')}
function spark(k:keyof Totals){
  const a=report.value!.trend.map(d=>d.totals[k]),max=Math.max(...a),lo=Math.min(...a)
  return a.map((v,i)=>i*88/(a.length-1)+','+(28-23*(v-lo)/(max-lo||1))).join(' ')
}
function inspect(e:PointerEvent){
  const bounds=(e.currentTarget as SVGElement).getBoundingClientRect()
  selected.value=Math.min(period.value-1,Math.max(0,Math.round(((e.clientX-bounds.left)/bounds.width*680-36)/608*(period.value-1))))
}
const focus=computed(()=>report.value!.trend[selected.value])
const rank=(r:Feature)=>[r.succeeded,r.eligible?r.succeeded/r.eligible:-1,r.succeeded?r.repeated/r.succeeded:-1,r.failed][mode.value]
const sorted=computed(()=>[...report.value!.features].sort((a,b)=>rank(b)-rank(a)))
function flip(key:string){
  if(hidden.value.has(key))hidden.value.delete(key)
  else if(hidden.value.size<2)hidden.value.add(key)
}
</script>

<template>
<header><nav>
  <div class="brand"><img :src="mark" alt="">GamePilot <span>Console</span></div>
  <slot/>
  <div class="system"><i :class="{bad:error}"></i>{{offline?'离线演示':error?'连接异常':'本机服务'}} <small>{{offline?'DEMO':'127.0.0.1'}}</small></div>
</nav></header>
<main>
  <div class="top">
    <div><div class="eyebrow">ANALYTICS <b>/</b> OVERVIEW</div><h1>产品洞察</h1></div>
    <div class="controls">
      <select v-if="!offline" v-model="source" aria-label="数据来源" class="source"><option value="demo">模拟数据</option><option value="lab">本机联调</option></select>
      <select v-model="version" aria-label="客户端版本"><option value="">全部版本</option><option v-for="v in report?.versions" :key="v" :value="v">v{{v}}</option></select>
      <div class="seg"><button v-for="n in [7,30]" :key="n" :aria-pressed="period===n" @click="period=n">近 {{n}} 天</button></div>
      <button v-if="!offline" class="refresh" aria-label="刷新" :disabled="busy" @click="load"><svg viewBox="0 0 24 24"><path d="M20 11a8 8 0 1 0-1 5M20 4v7h-7"/></svg></button>
    </div>
  </div>
  <section v-if="error" class="empty"><h2>无法读取本机服务</h2>请检查 GamePilot Server 是否运行。<button @click="load">重新连接</button></section>
  <template v-else-if="report">
    <div class="caption"><span>{{report.trend[0].day}} — {{report.today}}　UTC</span>
      <span>{{source==='demo'?'虚构样本 · 按模拟安装去重':'本机测试 · 按联调会话去重'}}　·　{{report.snapshots.toLocaleString()}} 份日快照<template v-if="!offline">　·　{{updated}} 刷新</template></span></div>
    <section v-if="!report.snapshots" class="empty"><h2>{{source==='demo'?'还没有模拟快照':'等待本机联调'}}</h2>
      <p>{{source==='demo'?'请用 Analytics 测试工具的 --demo 参数写入模拟数据。':'在独立开发客户端使用 --analytics-lab，开启本地统计和开发联调，完成新操作后同步。'}}</p>
      <button @click="load">刷新数据</button></section>
    <template v-else>
    <div class="cards">
      <article v-for="s in series" :key="s.key" :style="{'--accent':s.color}">
        <div class="metric"><i></i>{{s.label}} · {{source==='demo'?'安装数':'会话数'}}</div>
        <div class="value"><strong>{{totals[s.key].toLocaleString()}}</strong>
          <svg viewBox="0 0 88 32" aria-hidden="true"><polyline :points="spark(s.key)" :stroke="s.color"/></svg></div>
        <small>{{s.key==='active'?'今日有效使用 '+report.trend.at(-1)!.totals.active:'占有效使用 '+pct(totals[s.key],totals.active)}}</small>
      </article>
      <article><div class="metric"><i></i>多日使用率</div><div class="value"><strong>{{pct(totals.repeat,totals.active)}}</strong></div>
        <small>至少两天使用 · {{totals.repeat}}</small></article>
    </div>
    <div class="charts">
      <section>
        <div class="line"><h2>每日活跃趋势</h2><div class="legend"><button v-for="s in series" :key="s.key" :aria-pressed="!hidden.has(s.key)" @click="flip(s.key)"><i :style="{background:s.color}"></i>{{s.label}}</button></div></div>
        <div class="plot">
          <svg viewBox="0 0 680 212" @pointermove="inspect" @pointerleave="selected=-1" role="img" aria-label="每日有效使用、主动完成和自动辅助">
            <defs><linearGradient id="shade" x1="0" x2="0" y1="0" y2="1"><stop stop-color="#51e1c2" stop-opacity=".23"/><stop offset="100%" stop-color="#51e1c2" stop-opacity="0"/></linearGradient></defs>
            <g v-for="j in [0,1,2,3,4]" :key="j">
              <line x1="36" x2="644" :y1="y(j*cap/4)" :y2="y(j*cap/4)" stroke="#293547" stroke-dasharray="4 4"/>
              <text x="0" :y="y(j*cap/4)+4">{{j*cap/4}}</text>
            </g>
            <polygon v-if="!hidden.has('active')" :points="'36,178 '+points('active')+' 644,178'" fill="url(#shade)"/>
            <g v-for="(d,i) in report.trend" :key="d.day">
              <text v-if="period===7||i===29||i%5===0" :x="x(i)" y="204" text-anchor="middle">{{d.day.slice(5).replace('-','/')}}</text>
            </g>
            <line v-if="focus" :x1="x(selected)" :x2="x(selected)" y1="20" y2="178" stroke="#8294b4"/>
            <g v-for="s in series" :key="s.key" v-show="!hidden.has(s.key)">
              <polyline :points="points(s.key)" :stroke="s.color"/>
              <circle v-for="(d,i) in report.trend" :key="d.day" :cx="x(i)" :cy="y(d.totals[s.key])" :r="selected===i?5:period===7?3:0" :fill="s.color" stroke="#101621"/>
            </g>
          </svg>
          <aside v-if="focus" :style="selected<period/2?{right:'4%'}:{left:'6%'}">{{focus.day}}<div v-for="s in series" :key="s.key" :style="{color:s.color}">{{s.label}}　{{focus.totals[s.key]}}</div></aside>
        </div>
      </section>
      <section><div class="line"><h2>使用方式</h2><small>周期去重</small></div>
        <div class="breakdown">
          <div class="ring" :style="{background:totals.active?ring:'#26364d'}"><div><strong>{{totals.active}}</strong><small>有效使用</small></div></div>
          <div class="parts"><div v-for="s in split" :key="s.name"><i :style="{background:s.color}"></i>{{s.name}}<b>{{s.n}}</b></div></div>
        </div>
      </section>
    </div>
    <section class="features">
      <div class="line"><h2>功能表现</h2><select aria-label="功能排序" v-model="mode"><option v-for="(s,i) in ['成功数','覆盖率','复用率','失败数']" :key="s" :value="i">按{{s}}排序</option></select></div>
      <div class="scroll"><table><thead><tr><th>功能</th><th>使用成功</th><th>适用活跃</th><th>适用覆盖率</th><th>多日复用率</th><th>尝试成功率</th><th>出现失败</th></tr></thead>
      <tbody><template v-for="r in sorted" :key="r.key">
        <tr @click="detail=detail===r.key?'':r.key"><td><button :aria-expanded="detail===r.key"><span>{{detail===r.key?'−':'+'}}</span>{{labels[r.key]}}</button></td>
        <td><div class="bar"><div :style="{width:pct(r.succeeded,totals.active||1)}"></div></div>{{r.succeeded}}</td>
        <td>{{r.eligible}}</td><td>{{pct(r.succeeded,r.eligible)}}</td><td>{{pct(r.repeated,r.succeeded)}}</td><td>{{pct(r.succeeded,r.attempted)}}</td><td>{{r.failed}}</td></tr>
        <tr v-if="detail===r.key" class="expanded"><td colspan="7">{{r.key}}　·　{{r.attempted}} 尝试　/　{{r.succeeded}} 成功　/　{{r.repeated}} 至少两天成功。失败后重试成功的样本同时计入成功与出现失败。</td></tr>
      </template></tbody></table></div>
      <small>覆盖率按适用的活跃样本计算，复用率按成功样本计算。启动和托盘待机不计入活跃。统计结果不代表实际玩家人数。</small>
    </section>
    </template>
  </template>
  <section v-else class="empty">正在读取日快照…</section>
</main>
</template>
