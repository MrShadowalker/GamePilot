<script setup lang="ts">
import {computed,ref,onMounted,onUnmounted} from 'vue'
import {api,stamp} from './portal'
type Device={id:string,label:string,issued:string,expires:string,revoked:string|null}
const devices=ref<Device[]>([]),label=ref(''),days=ref(30),busy=ref(false),notice=ref('')
const secret=ref(''),visible=ref(false),copyState=ref('复制令牌'),pending=ref<Device>()
const dialog=ref<HTMLDialogElement>(), now=ref(Date.now()), history=ref(false)
const state=(d:Device)=>d.revoked?'已撤销':Date.parse(d.expires)<=now.value?'已过期':'有效'
const active=computed(()=>devices.value.filter(d=>state(d)==='有效'))
const rows=computed(()=>history.value?devices.value.filter(d=>state(d)!=='有效'):active.value)
const clock=setInterval(()=>now.value=Date.now(),15000)
let timer:number|undefined
function clear(){
  window.clearTimeout(timer)
  secret.value=''
  pending.value=undefined
  visible.value=false
  copyState.value='复制令牌'
}
function close(){dialog.value?.close();clear()}
onUnmounted(()=>{clearInterval(clock);clear();window.removeEventListener('pagehide',close)})
onMounted(()=>{window.addEventListener('pagehide',close);refresh()})
async function refresh(){
  busy.value=true
  try{devices.value=await api('/api/me/devices');notice.value=''}
  catch{notice.value='设备列表未能更新，请重新验证账号或刷新。'}
  finally{busy.value=false}
}
async function enroll(){
  if(busy.value||!label.value.trim())return
  busy.value=true
  try{
    const data=await api('/api/me/devices','POST',{label:label.value.trim(),days:days.value})
    secret.value=data.token
    label.value=''
    history.value=false
    dialog.value?.showModal()
    timer=window.setTimeout(close,120000)
    await refresh()
  }catch{notice.value='授权结果未确认。请先刷新列表，避免重复授权。'}
  finally{busy.value=false}
}
async function copy(){
  try{await navigator.clipboard.writeText(secret.value);copyState.value='已复制'}
  catch{copyState.value='请展开后手动复制'}
}
async function revoke(){
  if(!pending.value||busy.value)return
  busy.value=true
  try{
    await api('/api/me/devices/'+pending.value.id,'DELETE')
    close()
    await refresh()
  }catch{close();notice.value='未确认撤销结果，请刷新后核对。'}
  finally{busy.value=false}
}
</script>
<template>
  <div class="eyebrow">GAMEPILOT ID <b>/</b> DEVICES</div>
  <div class="gp-title"><h1>账号中心</h1><button :disabled="busy" @click="refresh">刷新设备</button></div>
  <p role="status" v-if="notice">{{notice}}</p>
  <div class="gp-grid">
    <section>
      <div class="gp-title"><h2>我的设备 · {{active.length}} 台有效</h2>
        <button :aria-pressed="history" @click="history=!history">{{history?'查看有效设备':'授权历史'}}</button>
      </div>
      <div v-for="d of rows" :key="d.id" class="gp-row">
        <div class="gp-icon"><svg viewBox="0 0 24 24"><rect x="2" y="4" width="20" height="13" rx="2"/><path d="M12 17v4m-5 0h10"/></svg></div>
        <div class="gp-grow"><strong>{{d.label}}</strong> <span class="gp-id">#{{d.id.slice(0,8)}}</span>
          <small>授权于 {{stamp(d.issued)}}</small><small>{{d.revoked?'撤销于':'到期于'}} {{stamp(d.revoked||d.expires)}}</small>
        </div>
        <span class="gp-tag" :class="{dim:history}">{{state(d)}}</span>
        <button v-if="!history" class="danger" :disabled="busy" @click="pending=d;dialog?.showModal()">撤销</button>
      </div>
      <p v-if="!rows.length">{{busy?'正在读取设备…':history?'暂无过期或已撤销的授权。':'还没有有效设备。填写设备名称即可授权。'}}</p>
    </section>
    <section class="gp-side">
      <h2>授权新设备</h2>
      <form @submit.prevent="enroll">
        <label>设备名称<input v-model="label" required maxlength="48" placeholder="例如 客厅游戏电脑"></label>
        <label>有效期<select v-model="days"><option v-for="d in [1,7,30,90]" :key="d" :value="d">{{d}} 天</option></select></label>
        <button class="primary" :disabled="busy||!label.trim()">生成设备令牌</button>
      </form>
      <p>令牌只允许上报使用统计。授权不会自动打开统计开关，撤销后该设备的后续上报将被拒绝。</p>
    </section>
  </div>
  <dialog ref="dialog" @close="clear" aria-labelledby="device-dialog">
    <template v-if="secret">
      <h2 id="device-dialog">保存设备令牌</h2>
      <p>仅本次提供，2 分钟后自动关闭。请保存在可信设备上，不要分享或截图。</p>
      <code v-if="visible">{{secret}}</code>
      <div class="gp-actions"><button @click="visible=!visible">{{visible?'隐藏':'显示令牌'}}</button>
      <button @click="copy">{{copyState}}</button><button class="primary" @click="close">完成</button></div>
    </template>
    <template v-else-if="pending">
      <h2 id="device-dialog">撤销「{{pending.label}}」的授权？</h2>
      <p>该设备将无法继续上报。重新授权需要生成新令牌。</p>
      <div class="gp-actions"><button @click="close">取消</button><button class="danger" :disabled="busy" @click="revoke">确认撤销</button></div>
    </template>
  </dialog>
</template>
