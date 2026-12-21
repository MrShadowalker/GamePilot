import { chromium } from 'playwright-core'
import {randomBytes} from 'node:crypto'
import {mkdirSync,readdirSync,readFileSync} from 'node:fs'
import {join} from 'node:path'
import assert from 'node:assert/strict'
const [dir,shots]=process.argv.slice(2)
mkdirSync(shots,{recursive:true})
const host='https://127.0.0.1:5187'
const browser=await chromium.launch({channel:process.env.GP_BROWSER||'chrome',headless:true,args:['--ignore-certificate-errors-spki-list='+process.env.GP_TEST_SPKI]})
const button=(p,name)=>p.getByRole('button',{name,exact:true})
const secret=()=>randomBytes(21).toString('hex')
const email='player-one@example.invalid',original=secret(),next=secret()
const errors=[]
async function open(){
  const p=await browser.newPage({viewport:{width:390,height:844}})
  p.on('pageerror',e=>errors.push(e.name))
  p.setDefaultTimeout(7000)
  await p.goto(host)
  await p.getByLabel('账号或邮箱').waitFor()
  return p
}
async function link(p,purpose){
  await button(p,purpose==='verify'?'注册账号':'忘记密码').click()
  await p.getByLabel('邮箱地址').fill(email)
  await button(p,purpose==='verify'?'发送验证邮件':'发送重置邮件').click()
  await p.getByRole('status').waitFor()
  for(let i=0;i<60;i++){
    for(const file of readdirSync(dir).filter(f=>f.endsWith('.mail'))){
      const body=readFileSync(join(dir,file),'utf8')
      const url=body.split('\n').find(l=>l.startsWith(host+'/#'+purpose+'='))
      if(body.startsWith(email+'\n') && url)return url
    }
    await new Promise(resolve=>setTimeout(resolve,100))
  }
  throw Error('Expected local verification message')
}
async function complete(p,url,password,signup){
  await p.goto('about:blank')
  await p.goto(url)
  if(signup)await p.getByLabel('玩家账号').fill('roadtrip')
  await p.getByLabel('新密码',{exact:true}).fill(password)
  await p.getByLabel('确认密码').fill(password)
  assert.ok(!p.url().includes('#'))
  await button(p,signup?'验证并创建账号':'确认重置密码').click()
  await p.getByLabel('账号或邮箱').waitFor()
}
async function login(p,password){
  await p.getByLabel('账号或邮箱').fill(email)
  await p.getByLabel('密码',{exact:true}).fill(password)
  await button(p,'登录').click()
  await p.getByRole('heading',{name:'账号中心'}).waitFor()
}
const call=(p,path,body)=>p.evaluate(async ([path,body])=>{
  const response=await fetch(path,body?{method:'POST',headers:{'Content-Type':'application/json','X-GamePilot-Local':'1'},body:JSON.stringify(body)}:{})
  return response.status
},[path,body])
try{
  const a=await open(),b=await open()
  await a.screenshot({path:join(shots,'login.png')})
  const verify=await link(a,'verify')
  assert.equal(await call(a,'/api/auth/complete',{purpose:'reset',token:verify.split('=')[1],password:original}),400)
  assert.equal(await call(a,'/api/auth/login',{loginId:email,password:original}),401)
  await complete(a,verify,original,true)
  assert.equal(await call(a,'/api/auth/complete',{purpose:'verify',token:verify.split('=')[1],username:'secondtest',password:original}),400)
  await login(a,original)
  const cookie=(await a.context().cookies()).find(v=>v.name==='__Host-gp')
  assert.ok(cookie?.httpOnly && cookie.secure && cookie.sameSite==='Strict')
  assert.equal(await call(a,'/api/admin/players'),403)
  await login(b,original)
  assert.equal(await a.evaluate(async()=> (await fetch('/api/auth/logout',{method:'POST'})).status),403)
  await button(a,'登录管理').click()
  await button(a,'结束会话').waitFor()
  await a.screenshot({path:join(shots,'sessions.png')})
  await button(a,'结束会话').click()
  await button(a,'结束会话').waitFor({state:'hidden'})
  assert.equal(await call(b,'/api/me'),401)
  await button(a,'关闭').click()
  await b.reload()
  const reset=await link(b,'reset')
  assert.equal(await call(a,'/api/me/devices',{label:'test',days:1}),200)
  await complete(b,reset,next,false)
  assert.equal(await call(a,'/api/me'),401)
  assert.equal(await call(b,'/api/auth/complete',{purpose:'reset',token:reset.split('=')[1],password:secret()}),400)
  assert.equal(await call(b,'/api/auth/login',{loginId:email,password:original}),401)
  await login(b,next)
  await b.getByText('还没有有效设备。',{exact:false}).waitFor()
  await button(b,'授权历史').click()
  await b.getByText('已撤销',{exact:true}).waitFor()
  await button(b,'登录管理').click()
  await button(b,'退出登录').click()
  await b.getByLabel('账号或邮箱').waitFor()
  assert.equal(await call(b,'/api/me'),401)
  assert.deepEqual(errors,[])
  console.log('PASS registration, local mail, single use, login, cookie flags, revocation, reset, device invalidation and logout')
}finally{await browser.close()}
