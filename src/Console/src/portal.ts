export async function api(path:string,method='GET',body?:unknown){
  const res=await fetch(path,{method,cache:'no-store',redirect:'error',
    headers:{'X-GamePilot-Local':'1',...(body?{'Content-Type':'application/json'}:{})},
    body:body?JSON.stringify(body):undefined})
  if(res.status===401 && !path.startsWith('/api/auth/'))window.dispatchEvent(new Event('signed-out'))
  if(!res.ok)throw Error(String(res.status))
  return [202,204].includes(res.status)?undefined:res.json()
}
export const stamp=(value:string)=>new Date(value).toLocaleString('zh-CN',{hour12:false,dateStyle:'short',timeStyle:'short'})
