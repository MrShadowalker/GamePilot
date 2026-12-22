<script setup lang="ts">
import {ref,onMounted} from 'vue'
import SignIn from './SignIn.vue'
import Sessions from './Sessions.vue'
import Insights from './App.vue'
import Devices from './Devices.vue'
import Marketplace from './market/Marketplace.vue'
import Players from './Players.vue'
import mark from '../../Desktop/Brand/mark.svg'
type Me={name:string,kind:'admin'|'viewer'|'player'}
const market=ref(false),marketEnabled=ref(false)
const signedOut=ref(false),legacy=ref(false)
window.addEventListener('signed-out',()=>{me.value=undefined;signedOut.value=true;overview.value=false;market.value=false})
window.addEventListener('pageshow',e=>{if(e.persisted&&!offline)location.reload()})
const offline='demoReports' in window
const me=ref<Me>(), overview=ref(false), failed=ref(false)
async function start(){
  failed.value=false;signedOut.value=false
  try{
    const health=offline?null:await (await fetch('/api/health')).json()
    marketEnabled.value=health?.market===true
    if(offline || health.storage==='sqlite'){
      legacy.value=true
      me.value={name:'viewer',kind:'viewer'}
      return
    }
    if(location.hash){signedOut.value=true;return}
    const response=await fetch('/api/auth/status')
    if(!response.ok) throw Error()
    const identity=await response.json()
    if(!identity.name){signedOut.value=true;return}
    me.value=identity
    document.title='GamePilot · '+(me.value?.kind==='player'?'账号中心':'运营控制台')
  }catch{failed.value=true}
}
window.addEventListener('hashchange',()=>{if(!offline && location.hash)location.reload()})
onMounted(start)
</script>
<template>
  <SignIn v-if="signedOut" @authenticated="start"/>
  <main v-else-if="!me" class="empty" role="status">
    {{failed?'无法确认登录身份，请检查账号或本机服务。':'正在验证身份…'}}
    <button v-if="failed" @click="start">重试</button>
  </main>
  <Insights v-else-if="me.kind==='viewer' || overview">
    <Sessions v-if="!legacy"/>
    <button class="gp-link" v-if="me.kind==='admin'" @click="overview=false">返回玩家管理</button>
  </Insights>
  <template v-else>
    <header><nav class="gp-nav">
      <div class="brand"><img :src="mark" alt="">GamePilot <span>{{me.kind==='admin'?'Console':'ID'}}</span></div>
      <button v-if="marketEnabled" class="gp-link" @click="market=!market">{{market?(me.kind==='admin'?'玩家管理':'账号中心'):(me.kind==='admin'?'审核工作台':'开发者后台')}}</button>
      <button v-if="me.kind==='admin'" class="gp-link" @click="overview=true">产品洞察 ↗</button>
      <Sessions/>
      <div class="gp-profile"><i></i>{{me.name}}</div>
    </nav></header>
    <main class="portal">
      <Marketplace v-if="market" :admin="me.kind==='admin'"/>
      <Devices v-else-if="me.kind==='player'"/>
      <Players v-else/>
    </main>
  </template>
</template>
