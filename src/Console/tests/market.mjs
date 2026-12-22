import {chromium} from 'playwright-core'
import assert from 'node:assert/strict'
import {resolve} from 'node:path'
import {mkdirSync} from 'node:fs'
const origin='https://127.0.0.1:5187'
const browser=await chromium.launch({channel:process.env.GP_BROWSER||'chrome',headless:true,args:['--ignore-certificate-errors-spki-list='+process.env.GP_TEST_SPKI]})
const errors=[]
mkdirSync(process.argv[2],{recursive:true})
async function login(username,password){
  const page=await browser.newPage({httpCredentials:{username,password,origin},viewport:{width:1366,height:880}})
  page.on('pageerror',e=>errors.push(e.message))
  page.setDefaultTimeout(8000)
  await page.goto(origin)
  await page.getByLabel('账号或邮箱').fill(username)
  await page.getByLabel('密码',{exact:true}).fill(password)
  await page.getByRole('button',{name:'登录',exact:true}).click()
  return page
}
async function layout(page,name){
  for(const width of [1366,390]){
    await page.setViewportSize({width,height:880})
    assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth))
    await page.screenshot({path:resolve(process.argv[2],name+'-'+width+'.png'),fullPage:true})
  }
}
const button=(p,name)=>p.getByRole('button',{name,exact:true})
try{
  const p=await login('player',process.env.GP_TEST_PLAYER)
  await button(p,'开发者后台').click()
  await p.getByLabel('安装包').setInputFiles(resolve(process.argv[2],'demo.gppkg'))
  await button(p,'提交审核').click()
  await button(p,'撤回').waitFor()
  await layout(p,'publisher')
  const a=await login('manager',process.env.GP_TEST_ADMIN)
  await button(a,'审核工作台').click()
  await button(a,'批准上架').waitFor()
  await layout(a,'review')
  await button(a,'批准上架').click()
  await a.getByLabel('处理理由').fill('已核对样本')
  await button(a,'确认批准上架').click()
  await button(a,'下架').waitFor()
  await button(p,'刷新').click()
  await p.getByText(/下载已上架包/).waitFor()
  await button(a,'下架').click()
  await a.getByLabel('处理理由').fill('测试结束')
  await button(a,'确认下架').click()
  await a.getByText(/测试结束/).waitFor()
  assert.deepEqual(errors,[])
  console.log('PASS market developer and reviewer interfaces at 1366 and 390')
}finally{await browser.close()}
