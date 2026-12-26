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

const plan = {
  "employees": [
    "E1",
    "E2"
  ],
  "shifts": [
    {
      "id": "A",
      "start": "2026-12-31T16:00:00",
      "end": "2027-01-01T01:00:00",
      "required": 2,
      "breaks": [
        {
          "start": "2026-12-31T20:00:00",
          "end": "2026-12-31T21:00:00"
        }
      ]
    }
  ],
  "assignments": [
    {
      "shiftId": "A",
      "employeeId": "E1"
    },
    {
      "shiftId": "A",
      "employeeId": "E2"
    }
  ],
  "leave": [],
  "minimumRestMinutes": 660
}
const valid = await call('reviews/validate',plan)
assert.equal(valid.valid,true)
assert.equal(valid.workMinutes.A,480)
plan.assignments[1].employeeId = 'E1'
const invalid = await call('reviews/validate',plan)
assert.equal(invalid.valid,false)
assert.ok(invalid.errors.some(e=>e.code==='DUPLICATE'))
assert.equal((await call('reviews')).length,0)
console.log('PASS: dynamic validation without persisting employee data')

const request = {plan:{...plan,employees:['E1','E2','E3'],
 assignments:[{shiftId:'A',employeeId:'E1'},{shiftId:'A',employeeId:'E2'}],
 leave:[{shiftId:'A',employeeId:'E1'}]}, row:0,preferences:{E3:1},mode:'offline'}
const proposal=await call('reviews/proposals',request)
assert.equal(proposal.original.recommended,'E3')
const route='reviews/proposals/'+proposal.id+'/decision'
await call(route,{employeeId:'E2',reason:'busy'},422)
const decisions=await Promise.all([1,2].map(i=>fetch('http://web/api/'+route,{
 method:'POST',headers:{'Content-Type':'application/json',Authorization:'Bearer '+token},
 body:JSON.stringify({employeeId:'E3',reason:'confirmed '+i})
})))
assert.deepEqual(decisions.map(r=>r.status).sort(),[200,409])
const [saved]=await call('reviews/proposals')
assert.equal(saved.decision.after,1)
assert.equal(saved.original.input.plan.assignments[0].employeeId,'E1')
await session()
assert.deepEqual(await call('reviews/proposals'),[])
await call(route,{employeeId:'E3',reason:'other'},404)
console.log('PASS: proposal snapshot, concurrent decision and owner isolation')

const monthPath='reviews/months/2028-02'
const days=Array.from({length:29},(_,i)=>String(i+1))
const grid=[['SG1/2028-02/V0',...days],['E1',...days.map(()=>'AM')],['E2',...days.map(()=>'PM')],['E3',...days.map(()=>'')]]
const batch={rows:grid,version:0}
grid[1][1]=''
await call(monthPath,batch,422)
assert.equal((await call(monthPath)).version,0)
grid[1][1]='AM'
await call(monthPath,batch)
await call(monthPath,batch,409)
const monthly=await call(monthPath)
assert.equal(monthly.version,1)
assert.equal(monthly.plan.assignments.length,58)
assert.equal(monthly.plan.shifts[0].breaks.length,1)
await session()
assert.equal((await call(monthPath)).version,0)
console.log('PASS: monthly import validation, revision and isolation')
