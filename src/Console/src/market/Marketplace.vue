<script setup lang="ts">
import {computed,ref,onMounted} from 'vue'
import {api,stamp} from '../portal'
const props=defineProps<{admin:boolean}>()
const base=props.admin?'/api/admin/market':'/api/me/market'
const states={pending:'待审核',published:'已上架',withdrawn:'已撤回',rejected:'已驳回',removed:'已下架',revoked:'已吊销'}
const verbs={approve:'批准上架',reject:'驳回',withdraw:'撤回',remove:'下架',revoke:'吊销公钥'}
type State=keyof typeof states
type Action=keyof typeof verbs
type Item={ticket:string,purged:boolean,checks?:{files:number,expandedSize:number,compatibility:string,findings:string[],passed:boolean},trial?:{passed:boolean,result:string,host:string,at:string},status:State,changed:string,size:number,sha:string,fingerprint:string,digest:string,
 info:{name:string,id:string,publisher:string,pluginVersion:string,description:string,permissions:string[],releaseNotes?:string,
 publisherCode:string,minHost:string,maxHostExclusive:string,dependencies?:{id:string,minVersion:string,maxVersionExclusive:string,publisherKey:string}[]},
 history:{action:State,reason:string,at:string}[]}
const stats=ref<{count:number,eligible:number,bytes:number,external:boolean}>()
const cleanup=ref<HTMLDialogElement>(),rotate=ref<HTMLDialogElement>(),proof=ref<unknown>()
async function sendProof(event:Event,id?:string){
  const input=event.target as HTMLInputElement
  const doc=input.files?.[0]
  if(!doc)return
  input.value=''
  try{
    if(doc.size>8192)throw Error()
    const data=JSON.parse(await doc.text())
    if(id)await refresh(()=>api(base+'/'+id+'/audit','POST',data))
    else{proof.value=data;rotate.value?.showModal()}
  }catch{message.value='请选择 PluginKit 生成的签名 JSON 文件。'}
}
const items=ref<Item[]>([]), code=ref(''), busy=ref(false), message=ref(''),filter=ref('all'),search=ref(''),ticket=ref('')
const file=ref<HTMLInputElement>(),reason=ref(''),dialog=ref<HTMLDialogElement>(),decision=ref<Action>('approve'),subject=ref<Item>()
const rows=computed(()=>items.value.filter(x=>(filter.value==='all'||x.status===filter.value)&&
  [x.info.name,x.info.publisher,x.info.id,x.info.pluginVersion,x.fingerprint].join(' ').toLowerCase().includes(search.value.trim().toLowerCase())))
const current=computed(()=>rows.value.find(x=>x.ticket===ticket.value)??rows.value[0])
const actions=computed<Action[]>(()=>{
  const s=current.value?.status
  if(!props.admin)return s==='pending'?['withdraw']:[]
  if(s==='pending')return ['approve','reject','revoke']
  return s==='published'?['remove','revoke']:[]
})
async function refresh(operation?:()=>Promise<unknown>){
  if(busy.value)return
  busy.value=true;message.value=''
  try{
    if(operation){await operation();filter.value='all';search.value='';ticket.value=''}
    const data=await api(base)
    if(props.admin)stats.value=await api(base+'/storage')
    items.value=data.items;code.value=data.code||''
    if(operation)message.value='已保存，列表已更新。'
  }catch(e){
    const status=(e as Error).message
    message.value=({400:'请检查包签名、清单和发布编号，或核对操作理由。',403:'账号权限或发布编号不匹配。',409:'状态、版本或密钥冲突，请刷新并检查提交记录与配额。',413:'请选择 16 MiB 以内的安装包。',429:'验证繁忙，请稍后重试。'} as Record<string,string>)[status]||'请求未完成，请刷新核对服务状态。'
  }finally{busy.value=false}
}
async function upload(){
  const body=file.value?.files?.[0]
  if(!body||!body.name.toLowerCase().endsWith('.gppkg')||body.size>16777216){message.value='请选择 16 MiB 以内的 .gppkg 文件。';return}
  await refresh(async()=>{
    const res=await fetch(base+'/upload',{method:'POST',body,redirect:'error',headers:{'X-GamePilot-Local':'1','Content-Type':'application/octet-stream'}})
    if(res.status===401)window.dispatchEvent(new Event('signed-out'))
    if(!res.ok)throw Error(String(res.status))
    if(file.value)file.value.value=''
  })
}
function ask(action:Action){subject.value=current.value;decision.value=action;reason.value='';dialog.value?.showModal()}
function commit(){
  const id=subject.value?.ticket
  if(!id||reason.value.trim().length<2)return
  dialog.value?.close()
  refresh(()=>api(base+'/'+id,'POST',{action:decision.value,reason:reason.value.trim()}))
}
onMounted(()=>refresh())
</script>
<template>
<div class="market">
  <div class="gp-title">
    <div><small>GAMEPILOT　 /　 PLUGINS</small><h1>{{admin?'审核工作台':'开发者后台'}}</h1></div>
    <button @click="refresh()" :disabled="busy">{{busy?'同步中…':'刷新'}}</button>
  </div>
  <section v-if="!admin" class="gp-side submit">
    <div v-if="code"><strong>发布编号　<code>"PublisherCode": "{{code}}"</code></strong>
      <p>在 plugin.json 填入 PublisherCode，重新签名并打包。该编号会公开，登录名和邮箱不会展示。每位开发者最多 12 个待审包，最多保留 100 个未清理版本。</p>
    </div>
    <div v-else><strong>成为插件开发者</strong><p>领取独立的公开发布编号，使用自己的密钥签名。提交后由管理员逐版审核。</p></div>
    <div v-if="code" class="upload"><input ref="file" aria-label="安装包" type="file" accept=".gppkg"><button class="primary" :disabled="busy" @click="upload">提交审核</button></div>
    <button v-else class="primary" :disabled="busy" @click="refresh(()=>api(base+'/enroll','POST'))">领取发布编号</button>
  </section>
  <details v-if="code">
    <summary>轮换发布密钥</summary>
    <p>先处理全部待审提交，在开发机使用 PluginKit rotate 和新旧两把密钥生成证明。请只上传证明，私钥保留在开发机。</p>
    <input type="file" accept=".json" aria-label="换钥证明" @change="sendProof($event)">
  </details>
  <dialog ref="rotate"><h2>确认轮换发布密钥</h2><p>旧密钥将停止投稿，已上架的历史版本保持有效。新包仍须逐版审核。</p>
    <button @click="rotate?.close()">取消</button>
    <button @click="rotate?.close();refresh(()=>api(base+'/rotate','POST',proof))">提交换钥证明</button>
  </dialog>
  <div v-if="stats" class="gp-title">
    <p>{{stats.external?'文件对象':'数据库'}} · {{stats.count}} 个包 · {{(stats.bytes/1048576).toFixed(2)}} MiB</p>
    <button :disabled="!stats.eligible||busy" @click="cleanup?.showModal()">清理历史包 · {{stats.eligible}}</button>
  </div>
  <dialog ref="cleanup"><h2>清理历史包</h2><p>永久清理超过 30 天的驳回、撤回、下架及吊销包体，每次最多 50 个。保留审核记录。</p>
    <button @click="cleanup?.close()">取消</button>
    <button class="danger" @click="cleanup?.close();refresh(()=>api(base+'/cleanup','POST'))">确认清理</button>
  </dialog>
  <div class="tools">
    <input v-model="search" aria-label="搜索插件" placeholder="搜索插件、发布者或指纹">
    <select v-model="filter" aria-label="状态"><option value="all">全部状态 · {{items.length}}</option>
      <option v-for="(name,key) in states" :key="key" :value="key">{{name}} · {{items.filter(x=>x.status===key).length}}</option>
    </select>
  </div>
  <p v-if="message" role="status">{{message}}</p>
  <div class="workspace" v-if="current">
    <section class="queue"><button v-for="row in rows" :key="row.ticket" :aria-pressed="current.ticket===row.ticket" @click="ticket=row.ticket">
      <b>{{row.info.name}}</b><span :class="row.status">{{states[row.status]}}</span><em>{{row.info.publisher}}　/　v{{row.info.pluginVersion}}</em>
    </button></section>
    <section class="detail">
      <small>{{states[current.status]}}　 /　 {{current.info.id}}　 /　 v{{current.info.pluginVersion}}</small>
      <h2>{{current.info.name}}</h2><p>{{current.info.description}}</p>
      <p>{{current.info.releaseNotes||'暂无版本说明'}}</p>
      <dl>
        <dt>发布者</dt><dd>{{current.info.publisher}} · {{current.info.publisherCode}}</dd>
        <dt>兼容范围</dt><dd>≥ {{current.info.minHost}} 且 &lt; {{current.info.maxHostExclusive}}</dd>
        <dt>声明权限</dt><dd>{{current.info.permissions.join(' · ')}}</dd>
        <dt>插件依赖</dt><dd>{{current.info.dependencies?.map(d=>d.id+' ['+d.minVersion+', '+d.maxVersionExclusive+') · '+d.publisherKey).join('、')||'无'}}</dd>
        <dt>公钥指纹</dt><dd><code>{{current.fingerprint}}</code></dd>
        <dt>内容摘要</dt><dd><code>{{current.digest}}</code></dd>
        <dt>文件 SHA-256</dt><dd><code>{{current.sha}}</code></dd>
      </dl>
      <a v-if="current.status==='published'||(admin&&current.status==='pending')" :href="(current.status==='published'?'/api/catalog/':base+'/')+current.ticket" download>
        {{current.status==='pending'?'下载待审样本':'下载已上架包'}} · {{(current.size/1024).toFixed(1)}} KiB ↓</a>
      <p v-if="current.purged">历史包体已清理</p>
      <div class="checks" v-if="current.checks">
        <b>{{current.checks.passed?'静态检查通过':'静态检查未通过'}} · {{current.checks.files}} 个文件 · 解压后 {{(current.checks.expandedSize/1048576).toFixed(2)}} MiB</b>
        <p>{{current.checks.compatibility}}　{{current.checks.findings.join('、')}}</p>
        <strong>{{current.trial?.result||'等待有效的隔离试运行报告'}}</strong>
        <details v-if="admin&&current.status==='pending'&&current.checks.passed" :key="current.ticket">
          <summary>导入试运行报告</summary>
          <p>在独立审核机运行 PluginKit audit，核对样本指纹和工单。七天内有效。</p>
          <code>{{current.ticket}}</code>
          <input type="file" accept=".json" aria-label="试运行报告" @change="sendProof($event,current.ticket)">
        </details>
      </div>
      <div class="gp-actions"><button v-for="action in actions" :key="action" :disabled="busy||(action==='approve'&&(!current.checks?.passed||!current.trial?.passed))" :class="{primary:action==='approve',danger:action==='revoke'}" @click="ask(action)">{{verbs[action]}}</button></div>
      <h3>处理记录</h3>
      <p v-for="entry in current.history" :key="entry.at">{{stamp(entry.at)}}　{{states[entry.action]}}　{{entry.reason}}</p>
    </section>
  </div>
  <section v-else-if="!busy">暂无匹配的提交记录。</section>
  <dialog ref="dialog">
    <form @submit.prevent="commit">
      <h2>{{verbs[decision]}} · {{subject?.info.name}} v{{subject?.info.pluginVersion}}</h2>
      <p v-if="decision==='revoke'">该公钥的所有在审及上架包将停止分发，后续投稿也会被拒绝。不可撤销。</p>
      <p v-if="decision==='approve'">请核对发布者、权限、依赖及隔离测试结果。确认后该版本可以公开下载。</p>
      <label>处理理由（开发者可见）<input v-model="reason" required minlength="2" maxlength="400"></label>
      <div class="gp-actions"><button type="button" @click="dialog?.close()">取消</button><button class="primary" :disabled="reason.trim().length<2">确认{{verbs[decision]}}</button></div>
    </form>
  </dialog>
</div>
</template>
<style scoped>
summary{cursor:pointer;color:var(--mint);padding:12px 0}.checks{margin-top:16px;background:#0c1725;padding:18px;border-radius:12px}
.market{padding-bottom:64px;overflow-wrap:anywhere}
.market small,.market span,.market a{color:var(--mint);font-weight:600}
h1,h2{margin:6px 0 12px}
.tools,.submit,.upload,.workspace{display:grid;gap:16px;align-items:start}
.submit{margin:16px 0;grid-template-columns:1.4fr 1fr;align-items:center}
.tools{grid-template-columns:1fr 180px;margin:22px 0 14px}
.workspace{grid-template-columns:minmax(260px,32%) minmax(0,1fr)}
.market .queue{padding:8px;max-height:66vh;overflow:auto}
.queue button{display:grid;grid-template-columns:1fr auto;gap:6px;text-align:left;width:100%;background:transparent;border-color:transparent;padding:14px}
.queue button:hover,.queue button[aria-pressed=true]{background:#192f3c;border-color:#38616a}
.market span.revoked,.market span.rejected{color:#ffac99}.market span.pending{color:#f6cf81}
.market span.removed,.market span.withdrawn{color:var(--muted)}
.market dd code{padding:6px 9px;margin:0}
em{grid-column:1/-1;font-size:13px;font-style:normal;color:var(--muted)}
dl{display:grid;grid-template-columns:102px minmax(0,1fr);gap:12px;border-block:1px solid var(--line);padding:20px 0}
dt{color:var(--muted)}dd{margin:0}code{font:13px/1.55 Consolas,monospace}
.gp-actions{margin:22px 0;flex-wrap:wrap}.market dialog{width:min(490px,94vw)}dialog::backdrop{background:#050916c9}
@media(max-width:760px){.submit,.workspace,.tools{grid-template-columns:minmax(0,1fr)}.market .queue{max-height:215px}.market section{padding:16px}dl{grid-template-columns:1fr;gap:5px}dd{margin-bottom:8px}}
</style>
