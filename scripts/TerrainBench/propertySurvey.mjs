function sample(a,x,y,w,h){
 const i=Math.floor(x),j=Math.floor(y);
 if(i<0||j<0||i+1>=w||j+1>=h)return null;
 const k=i+j*w,z=[a[k],a[k+1],a[k+w],a[k+w+1]];
 if(z.some(v=>v==null))return null;
 const u=x-i,v=y-j;
 return (1-v)*((1-u)*z[0]+u*z[1])+v*((1-u)*z[2]+u*z[3]);
}

export function surveyComparison(input,match,source,native,standard){
 const x=match.x-input.x-.5,y=input.h-(match.y-input.y)-.5;
 function difference(grid){
   if(!grid)return null;
   const z=sample(grid,x,y,input.w,input.h);
   return z==null?null:z-match.Z;
 }
 const dem=difference(source);
 return {x,y,height:match.Z,cover:match.Cover,project:match.Project,record:match.Row,
   date:match.date,supplemental:match.supplemental,clearance:match.clearance,
   original:match.original,dem,native:dem==null?null:difference(native),
   standard:dem==null?null:difference(standard)};
}
export {sample};
