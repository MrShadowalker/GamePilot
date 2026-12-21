import {chromium} from 'playwright-core'
import {readFileSync} from 'node:fs'

const html=readFileSync(0,'utf8')
const browser=await chromium.launch({channel:process.env.GP_BROWSER||'chrome',headless:true})
try {
  const page=await browser.newPage()
  const origin='https://example.invalid/api/auth/wechat/callback'
  await page.route('**/*',route=>{
    const url=route.request().url()
    if(url===origin)return route.fulfill({contentType:'text/html; charset=utf-8',body:html,
      headers:{'content-security-policy':"default-src 'self'; frame-ancestors 'none'; object-src 'none'; base-uri 'none'"}})
    if(url.startsWith('http://127.0.0.1:'))return route.continue()
    return route.abort()
  })
  await page.goto(origin)
  await page.getByText('已交回 GamePilot').waitFor({timeout:12000})
} finally {
  await browser.close()
}
