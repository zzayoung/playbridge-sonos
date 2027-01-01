'use strict';
const languages=['zh-CN','zh-TW','en','ja','ko','de','fr','es','pt-BR'];
const langNames=['简体中文','繁體中文','English','日本語','한국어','Deutsch','Français','Español','Português (BR)'];
const requested=localStorage.getItem('language')||navigator.language;
const found=requested.startsWith('zh')?(/TW|HK|Hant|MO/i.test(requested)?1:0):languages.findIndex(x=>x.split('-')[0]===requested.split('-')[0]);
const langIndex=found===-1?2:found;
const language=languages[langIndex];
function T(s) {
  return langIndex&&Object.hasOwnProperty.call(catalog,s)?catalog[s][langIndex-1]:s;
}
document.documentElement.lang=language;
const walker=document.createTreeWalker(document.body,NodeFilter.SHOW_TEXT);
let node;
while((node=walker.nextNode())){
  if(node.nodeValue.trim())node.nodeValue=T(node.nodeValue);
}
for(const element of document.querySelectorAll('[aria-label],[placeholder]')){
  for(const key of ['aria-label','placeholder'])if(element.hasAttribute(key))element.setAttribute(key,T(element.getAttribute(key)));
}
const picker=document.querySelector('#language');
langNames.forEach((name,i)=>picker.add(new Option(name,languages[i])));
picker.value=language;
picker.onchange=()=>{localStorage.setItem('language',picker.value);location.reload()};
