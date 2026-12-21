<script setup lang="ts">
import {ref} from 'vue'
import {api,stamp} from './portal'
type Session={id:string,current:boolean,started:string,seen:string,expires:string}
const dialog=ref<HTMLDialogElement>(),items=ref<Session[]>([]),error=ref(''),busy=ref(false)
async function manage(id?:string){
  if(busy.value)return
  busy.value=true;error.value=''
  try{
    if(id)await api('/api/me/sessions/'+id,'DELETE')
    items.value=await api('/api/me/sessions')
  }catch{error.value='无法更新登录记录，请重新打开。'}
  finally{busy.value=false}
}
async function logout(){
  try{await api('/api/auth/logout','POST');location.replace('/')}
  catch{error.value='退出失败，请检查服务后重试。'}
}
</script>
<template>
  <button class="gp-link" @click="dialog?.showModal();manage()">登录管理</button>
  <div class="portal">
    <dialog ref="dialog" class="sessions" aria-label="登录管理">
      <div class="gp-title"><h2>登录管理</h2><button @click="dialog?.close()">关闭</button></div>
      <p>连续 30 分钟无请求或登录满 7 天后失效。退出登录不会撤销设备上报授权。</p>
      <p role="status" v-if="error">{{error}}</p>
      <div class="gp-row" v-for="item in items" :key="item.id">
        <div class="gp-grow"><strong>{{item.current?'本次登录':'其他登录'}} · {{item.id.slice(0,8)}}</strong>
          <small>登录于 {{stamp(item.started)}} · 上次活动 {{stamp(item.seen)}}</small>
        </div>
        <button v-if="!item.current" :disabled="busy" @click="manage(item.id)">结束会话</button>
      </div>
      <button class="danger" :disabled="busy" @click="logout">退出登录</button>
    </dialog>
  </div>
</template>
