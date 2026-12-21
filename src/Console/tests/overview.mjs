import { chromium } from 'playwright-core'
import assert from 'node:assert/strict'
import { resolve } from 'node:path'
import { readFileSync,writeFileSync } from 'node:fs'
import {pathToFileURL} from 'node:url'
const browser=await chromium.launch({channel:process.env.GP_BROWSER||'chrome',headless:true,args:['--ignore-certificate-errors-spki-list='+process.env.GP_TEST_SPKI]})
try {
  const page=await browser.newPage({httpCredentials:{username:'viewer',password:process.env.GP_VIEW_KEY,origin:'https://127.0.0.1:5187'},viewport:{width:1440,height:1050}})
  const errors=[]
  page.on('pageerror',e=>errors.push(e.message))
  page.on('console',m=>{if(m.type()==='error')errors.push(m.text())})
  page.setDefaultTimeout(5000)
  page.on('response',r=>{if(r.status()===404)errors.push('missing: '+r.url())})
  await page.goto('https://127.0.0.1:5187/')
  if(process.env.GP_STORAGE==='postgres'){
    await page.getByLabel('账号或邮箱').fill('viewer')
    await page.getByLabel('密码',{exact:true}).fill(process.env.GP_VIEW_KEY)
    await page.getByRole('button',{name:'登录',exact:true}).click()
  }
  const shoot=async name=>page.screenshot({path:resolve(process.argv[2],name+'.png'),fullPage:true})
  await page.locator('.cards').waitFor()
  assert.equal(await page.locator('tbody tr').count(),8)
  assert.ok(await page.locator('.brand img').evaluate(e=>e.naturalWidth>0))
  await shoot('console')
  await page.getByText('近 30 天').click()
  await page.locator('.cards').waitFor()
  assert.equal(await page.locator('.plot circle').count(),90)
  await page.getByLabel('客户端版本').selectOption('0.7.4')
  await page.locator('.cards').waitFor()
  await page.getByLabel('功能排序').selectOption('3')
  await page.locator('tbody button').first().click()
  await page.locator('.expanded').waitFor()
  await page.locator('.plot svg').hover()
  await page.locator('aside').waitFor()
  await shoot('filtered')
  await page.getByLabel('数据来源').selectOption('lab')
  await page.getByText('等待本机联调').waitFor()
  await page.getByLabel('数据来源').selectOption('demo')
  await page.locator('.cards').waitFor()
  await page.setViewportSize({width:390,height:844})
  assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth))
  await shoot('mobile')
  await page.route('**/api/v1/**',route=>route.fulfill({status:503}))
  await page.getByLabel('刷新',{exact:true}).click()
  await page.getByText('无法读取本机服务').waitFor()
  await page.unroute('**/api/v1/**')
  await page.getByText('重新连接').click()
  await page.locator('.cards').waitFor()
  assert.deepEqual(errors.filter(x=>!x.includes('503')&&!x.includes('favicon')),[])
  // Build an offline review copy from the synthetic partition only.
  const reports={}
  for(const days of [7,30]){
    const get=async q=>{
      reports[q]=await page.evaluate(async query=>{
        const res=await fetch('/api/v1/demo/overview?'+query)
        if(!res.ok) throw new Error('Report unavailable')
        return res.json()
      },q)
    }
    const q='days='+days
    await get(q)
    for(const v of reports[q].versions) await get(q+'&version='+v)
  }
  const read=file=>readFileSync(new URL('../../Server/wwwroot/'+file,import.meta.url),'utf8')
  const html=read('index.html')
  const icon=html.match(/href="(\/assets\/[^"]+\.svg)"/)[1]
  const svg='data:image/svg+xml;base64,'+Buffer.from(read(icon.slice(1))).toString('base64')
  const bundle=read(html.match(/src="\/([^"]+\.js)"/)[1])
  const js=bundle.replaceAll(icon,svg)
  const css=read(html.match(/href="\/([^"]+\.css)"/)[1])
  const out=resolve(process.argv[2],'GamePilot-Console.html')
  const data=JSON.stringify(reports).replaceAll('<','\\u003c')
  writeFileSync(out,'<!doctype html><html lang="zh-CN"><meta charset="UTF-8"><meta name="viewport" content="width=device-width,initial-scale=1"><meta http-equiv="Content-Security-Policy" content="connect-src \'none\'"><title>GamePilot Console · 离线模拟</title><style>body{margin:0}'+css+'</style><div id="app"></div><script>window.demoReports='+data+'</script><script type="module">'+js.replaceAll('</script','<\\/script')+'</script></html>')
  await page.goto(pathToFileURL(out).href)
  await page.getByText('近 30 天').click()
  await page.getByLabel('客户端版本').selectOption('0.7.3')
  await page.locator('.cards').waitFor()
  assert.ok(await page.locator('.brand img').evaluate(e=>e.naturalWidth>0))
  console.log('PASS console rendering, period, version, sort, detail, hover, source, mobile, retry')
}finally{await browser.close()}
