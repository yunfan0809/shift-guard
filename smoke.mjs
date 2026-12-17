import assert from 'node:assert/strict'
import {setTimeout as sleep} from 'node:timers/promises'
import {createHmac} from 'node:crypto'

let token
async function call(path,body,status=200,extra={}){
 const res=await fetch('http://web/api/'+path,{
  method:body===undefined?'GET':'POST',
  headers:{'Content-Type':'application/json','Accept':'application/json',Authorization:'Bearer '+token,...extra},
  body: JSON.stringify(body)
 })
 const text=await res.text()
 assert.equal(res.status,status,path+' '+text.slice(0,160))
 return text?JSON.parse(text):null
}
async function session(){
 const result=await call('session',{})
 token=result.token
 assert.ok(token)
}
for(let i=0;;i++){
 try{await session();break}catch(e){if(i>=12)throw e;await sleep(1000)}
}
const repaired=await call('reviews',{mode:'repair',raw:'[]'})
assert.equal(repaired.mode,"repair")
assert.equal(repaired.result.trace.length,3)
assert.equal(repaired.result.schedule.length,4)
const rejected=await call('reviews',{mode:'repeat',raw:'{'})
assert.equal(rejected.result.schedule,null)
assert.equal((await call('reviews')).length,2)
await session()
assert.deepEqual(await call('reviews'),[])
console.log('PASS: validation, retry, manual fallback, PostgreSQL isolation')
