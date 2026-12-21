<script setup lang="ts">
import {ref,onMounted} from 'vue'
import Insights from './App.vue'
import Devices from './Devices.vue'
import Players from './Players.vue'
import mark from '../../Desktop/Brand/mark.svg'
type Me={name:string,kind:'admin'|'viewer'|'player'}
const offline='demoReports' in window
const me=ref<Me>(), overview=ref(false), failed=ref(false)
async function start(){
  failed.value=false
  try{
    if(offline || (await (await fetch('/api/health')).json()).storage==='sqlite'){
      me.value={name:'viewer',kind:'viewer'}
      return
    }
    const response=await fetch('/api/me')
    if(!response.ok) throw Error()
    me.value=await response.json()
    document.title='GamePilot · '+(me.value?.kind==='player'?'账号中心':'运营控制台')
  }catch{failed.value=true}
}
onMounted(start)
</script>
<template>
  <main v-if="!me" class="empty" role="status">
    {{failed?'无法确认登录身份，请检查账号或本机服务。':'正在验证身份…'}}
    <button v-if="failed" @click="start">重试</button>
  </main>
  <Insights v-else-if="me.kind==='viewer' || overview">
    <button class="gp-link" v-if="me.kind==='admin'" @click="overview=false">返回玩家管理</button>
  </Insights>
  <template v-else>
    <header><nav class="gp-nav">
      <div class="brand"><img :src="mark" alt="">GamePilot <span>{{me.kind==='admin'?'Console':'ID'}}</span></div>
      <button v-if="me.kind==='admin'" class="gp-link" @click="overview=true">产品洞察 ↗</button>
      <div class="gp-profile"><i></i>{{me.name}}</div>
    </nav></header>
    <main class="portal">
      <Devices v-if="me.kind==='player'"/>
      <Players v-else/>
    </main>
  </template>
</template>
