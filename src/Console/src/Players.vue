<script setup lang="ts">
import {ref,onMounted} from 'vue'
import {api,stamp} from './portal'
const actions={disable:'停用',enable:'启用',revoke:'撤销全部授权'}
type Action=keyof typeof actions
type Player={name:string,enabled:boolean,locked:boolean,devices:number,generation:number}
type Entry={actor:string,subject:string,occurred:string,seq:number,action:Action,affected:number}
type Result={total:number,enabled:number,matches:number,rows:Player[],audit:Entry[]}
const data=ref<Result>(),search=ref(''),state=ref('all'),page=ref(0),busy=ref(false),notice=ref('')
const pending=ref<{row:Player,action:Action}>(),dialog=ref<HTMLDialogElement>()
async function load(index=0){
  if(busy.value)return
  busy.value=true
  notice.value=''
  try{
    const query=new URLSearchParams({search:search.value.trim(),state:state.value,page:String(index)})
    data.value=await api('/api/admin/players?'+query)
    page.value=index
  }catch{data.value=undefined;notice.value='无法加载玩家列表，请检查登录身份后刷新。'}
  finally{busy.value=false}
}
onMounted(()=>load())
function ask(row:Player,action:Action){pending.value={row,action};dialog.value?.showModal()}
async function confirm(){
  if(!pending.value||busy.value)return
  const {row,action}=pending.value
  busy.value=true
  let message=''
  try{
    await api('/api/admin/players','POST',{name:row.name,generation:row.generation,action})
    message=row.name+' · '+actions[action]+'成功'
  }catch(e){message=e instanceof Error&&e.message==='409'?'账号状态已变更，请核对后重试。':'操作未确认，请核对账号和操作记录。'}
  finally{dialog.value?.close();busy.value=false}
  await load(0)
  if(data.value)notice.value=message
}
</script>
<template>
  <div class="eyebrow">OPERATIONS <b>/</b> PLAYERS</div>
  <div class="gp-title"><h1>玩家管理</h1><button :disabled="busy" @click="load(page)">刷新列表</button></div>
  <p v-if="notice" role="status">{{notice}}</p>
  <div class="gp-grid">
    <section>
      <div class="gp-counts" v-if="data">
        <div>玩家账号<strong>{{data.total}}</strong></div>
        <div>已启用<strong>{{data.enabled}}</strong></div>
        <div>已停用<strong>{{data.total-data.enabled}}</strong></div>
      </div>
      <form class="gp-filter" @submit.prevent="load()">
        <input aria-label="搜索玩家" v-model="search" placeholder="按玩家账号搜索" type="search" maxlength="32">
        <select v-model="state" aria-label="账号状态" :disabled="busy" @change="load()">
          <option value="all">全部状态</option><option value="enabled">已启用</option><option value="disabled">已停用</option>
        </select>
        <button class="primary" :disabled="busy">查询</button>
      </form>
      <div v-for="row of data?.rows" :key="row.name" class="gp-row">
        <div class="gp-grow"><strong>{{row.name}}</strong><small>{{row.devices}} 台有效设备</small></div>
        <span class="gp-tag" :class="{dim:!row.enabled}">{{row.locked?'待重置':row.enabled?'已启用':'已停用'}}</span>
        <div class="gp-actions" v-if="!row.locked">
          <button v-if="row.enabled && row.devices" :disabled="busy" @click="ask(row,'revoke')">撤销全部授权</button>
          <button :class="{danger:row.enabled}" :disabled="busy" @click="ask(row,row.enabled?'disable':'enable')">{{row.enabled?'停用':'启用'}}</button>
        </div>
      </div>
      <p v-if="!data?.rows.length">{{busy?'正在读取账号…':'没有匹配的玩家账号'}}</p>
      <div class="gp-title" v-if="data"><small>共 {{data.matches}} 个账号 · 第 {{page+1}} 页</small>
        <div class="gp-actions"><button :disabled="busy||!page" @click="load(page-1)">上一页</button>
        <button :disabled="busy||(page+1)*15>=data.matches" @click="load(page+1)">下一页</button></div>
      </div>
    </section>
    <section class="gp-side">
      <h2>最近操作</h2><p>显示所有管理员最近 12 条玩家管理记录。</p>
      <div v-for="a in data?.audit" :key="a.seq" class="gp-entry">
        <strong>{{a.subject}} · {{actions[a.action]}}</strong>
        <small>{{stamp(a.occurred)}} · {{a.actor}} · 撤销 {{a.affected}} 台</small>
      </div>
      <p v-if="!data?.audit.length">暂无操作记录</p>
    </section>
  </div>
  <dialog ref="dialog" aria-labelledby="action-title" @close="pending=undefined">
    <template v-if="pending">
      <h2 id="action-title">{{pending.row.name}} · 确认{{actions[pending.action]}}？</h2>
      <p>{{pending.action==='enable'?'重新启用后，之前撤销的令牌仍然无效。':pending.action==='disable'?'玩家将无法登录，所有有效设备的授权都会被撤销。':'保留玩家登录权限，所有设备均需重新授权。'}}</p>
      <div class="gp-actions"><button @click="dialog?.close()">取消</button>
      <button :disabled="busy" class="danger" @click="confirm">确认{{actions[pending.action]}}</button></div>
    </template>
  </dialog>
</template>
