<script setup lang="ts">
import {ref,onUnmounted} from 'vue'
import {api} from './portal'
import mark from '../../Desktop/Brand/mark.svg'
const emit=defineEmits(['authenticated'])
type Mode='login'|'register'|'forgot'|'verify'|'reset'
const titles={login:'登录 GamePilot',register:'创建玩家账号',forgot:'找回密码',verify:'完成注册',reset:'设置新密码'}
const submitText={login:'登录',register:'发送验证邮件',forgot:'发送重置邮件',verify:'验证并创建账号',reset:'确认重置密码'}
let fragment=/^#(verify|reset)=([A-F0-9]{64})$/.exec(location.hash)
if(location.hash)history.replaceState(null,'',location.pathname)
const mode=ref<Mode>(fragment?fragment[1] as Mode:'login')
let proof=fragment?.[2]
fragment=null
const loginId=ref(''),email=ref(''),username=ref(''),password=ref(''),repeat=ref(''),message=ref(''),busy=ref(false)
const delay=ref(0)
const clock=setInterval(()=>{if(delay.value)delay.value--},1000)
onUnmounted(()=>clearInterval(clock))
function go(next:Mode){
  if(next==='login')proof=undefined
  mode.value=next;password.value='';repeat.value='';message.value=''
}
async function submit(){
  if(busy.value)return
  busy.value=true;message.value=''
  try{
    if(mode.value==='login'){
      await api('/api/auth/login','POST',{loginId:loginId.value.trim(),password:password.value})
      emit('authenticated')
    }else if(mode.value==='register'||mode.value==='forgot'){
      await api('/api/auth/email','POST',{email:email.value.trim(),purpose:mode.value==='register'?'verify':'reset'})
      message.value='如果邮箱符合条件，你会收到一封邮件。请在 15 分钟内打开链接，也可以检查垃圾邮件。'
      delay.value=60
    }else{
      if(password.value!==repeat.value){message.value='两次输入的密码不一致。';return}
      const registering=mode.value==='verify'
      await api('/api/auth/complete','POST',{username:registering?username.value:undefined,password:password.value,token:proof,purpose:mode.value})
      if(registering)loginId.value=username.value
      go('login')
      message.value=registering?'邮箱验证成功，请登录。':'密码已重置，旧会话和设备授权已失效。请重新登录。'
    }
  }catch(e){
    const code=e instanceof Error?e.message:''
    message.value=code==='429'?'请求较多，请稍后再试。':code==='401'?'账号或密码不正确，或账号不可用。':
      code==='409'?'该账号名不可用，请更换。':code==='400'?(proof?'链接已失效或内容不符合要求，请检查或重新申请。':'请填写有效邮箱。'):'服务暂时不可用，请稍后重试。'
  }finally{busy.value=false;password.value='';repeat.value=''}
}
</script>
<template>
  <main class="portal auth">
    <section>
      <div class="brand"><img :src="mark" alt="">GamePilot <span>ID</span></div>
      <h1>{{titles[mode]}}</h1>
      <form @submit.prevent="submit">
        <label v-if="mode==='login'">账号或邮箱<input v-model="loginId" autocomplete="username" maxlength="254" required></label>
        <template v-if="mode==='register'||mode==='forgot'">
          <p>{{mode==='register'?'先验证邮箱，再设置玩家账号和密码。':'输入已验证的玩家邮箱，获取重置链接。'}}</p>
          <label>邮箱地址<input v-model="email" type="email" autocomplete="email" maxlength="254" required></label>
        </template>
        <template v-else>
          <label v-if="mode==='verify'">玩家账号<input v-model="username" pattern="[a-z][a-z0-9_\-]{2,31}" autocomplete="username" required>
            <small>3 至 32 位，小写字母开头，可含数字、下划线和短横线。</small></label>
          <label>{{mode==='login'?'密码':'新密码'}}<input v-model="password" type="password" :autocomplete="mode==='login'?'current-password':'new-password'" minlength="16" maxlength="128" required></label>
          <template v-if="mode!=='login'">
            <small>使用 16 至 128 个字符，建议使用密码管理器生成。</small>
            <label>确认密码<input v-model="repeat" type="password" autocomplete="new-password" minlength="16" maxlength="128" required></label>
          </template>
        </template>
        <p role="status" v-if="message">{{message}}</p>
        <button class="primary" :disabled="busy||!!(delay&&(mode==='register'||mode==='forgot'))">{{(mode==='register'||mode==='forgot')&&delay?delay+' 秒后可重发':submitText[mode]}}</button>
      </form>
      <div class="gp-actions">
        <template v-if="mode==='login'"><button :disabled="busy" @click="go('forgot')">忘记密码</button><button :disabled="busy" @click="go('register')">注册账号</button></template>
        <button v-else :disabled="busy" @click="go('login')">返回登录</button>
      </div>
    </section>
  </main>
</template>
