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
  await p.getByText('desktop',{exact:true}).waitFor()
  await p.getByLabel('设备名称').fill('客厅游戏电脑')
  await button(p,'生成设备令牌').click()
  await button(p,'显示令牌').click()
  assert.equal((await p.locator('code').innerText()).length,64)
  await button(p,'完成').click()
  await p.getByText('客厅游戏电脑',{exact:true}).waitFor()
  assert.equal(await p.locator('code').count(),0)
  await layout(p,'devices')
  await p.locator('.gp-row').filter({hasText:'客厅游戏电脑'}).getByRole('button').click()
  await button(p,'确认撤销').click()
  await p.getByText('客厅游戏电脑',{exact:true}).waitFor({state:'hidden'})
  await button(p,'授权历史').click()
  await p.getByText('已撤销',{exact:true}).waitFor()
  const a=await login('manager',process.env.GP_TEST_ADMIN)
  await a.getByLabel('搜索玩家').fill('player')
  await button(a,'查询').click()
  await button(a,'撤销全部授权').click()
  await button(a,'确认撤销全部授权').click()
  await a.getByText('0 台有效设备').waitFor()
  await button(a,'停用').click()
  await button(a,'确认停用').click()
  await button(a,'启用').click()
  await button(a,'确认启用').click()
  await a.getByText('player · 启用成功').waitFor()
  await layout(a,'operations')
  await button(a,'产品洞察 ↗').click()
  await a.locator('.cards').waitFor()
  await button(a,'返回玩家管理').click()
  await a.locator('.gp-row').first().waitFor()
  assert.deepEqual(errors,[])
  console.log('PASS player enrollment, revoke, history, admin actions, audit, analytics and narrow screens')
}finally{await browser.close()}
