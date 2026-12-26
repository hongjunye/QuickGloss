using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace QuickGloss {
    // The native translator can drop one part of a compound name or invent
    // a spelling. An inline gloss often restores the name but changes syntax
    // elsewhere. Use the second inference as evidence for a single span only.
    internal sealed class CompoundName {
        static readonly Regex tokens=new Regex(@"[A-Za-z0-9]+|[^\sA-Za-z0-9\-‐‑]");
        static readonly Regex join=new Regex(@"^[A-Za-z \-‐‑]+$");
        static readonly Regex protectedWord=new Regex(@"(?i)^(?:non|not|without|any|and|but|negativ\w*|positiv\w*|unconfirmed|suspected|possible|low|high|other|less|more|new|severe|mild|early|late|prior|past|likely|only|the|with|from|for)$");
        internal readonly string Source,Target;
        readonly Regex pattern;
        readonly string[] words;
        internal CompoundName(string source,string target) {
            Source=source;Target=target;
            words=Regex.Split(target,@"[ \-]+");
            pattern=new Regex(@"(?<![A-Za-z0-9\-])"+String.Join(@"[ \-‐‑]+",words.Select(Regex.Escape))+
                              @"s?(?![A-Za-z0-9\-])",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
        }
        static bool Same(string a,string b) {return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
        static bool CanAlign(string expected,string actual,int position,int length) {
            return Same(expected,actual) || position==length-1 && Same(expected+"s",actual);
        }
        bool Near(Match[] list,int index,int size) {
            // Accept one absent word, or one misspelling. Never remove an
            // extra token, an abbreviation, a negation or a number.
            if(words.Length<3 || index+size>list.Length)return false;
            int off=0;
            bool used=false;
            for(int j=0;j<words.Length;j++) {
                if(off<size && CanAlign(words[j],list[index+off].Value,j,words.Length)) {off++;continue;}
                if(used)return false;
                used=true;
                if(size==words.Length) {
                    string old=list[index+off++].Value;
                    if(old.Length<3 || protectedWord.IsMatch(old) || !Regex.IsMatch(old,@"^[A-Za-z][a-z]+$"))return false;
                }
            }
            return used && off==size;
        }
        internal bool Missing(string answer) {
            if(pattern.IsMatch(answer))return false;
            var current=tokens.Matches(answer).Cast<Match>().ToArray();
            for(int i=0;i<current.Length;i++)
                if(Near(current,i,words.Length) || Near(current,i,words.Length-1))return true;
            return false;
        }
        static bool Anchors(Match[] before,int i,Match[] after,int j,int step) {
            for(int k=0;k<2;k++,i+=step,j+=step) {
                bool end=i<0 || i>=before.Length;
                if(end || j<0 || j>=after.Length)return end && (j<0 || j>=after.Length);
                if(!Same(before[i].Value,after[j].Value))return false;
            }
            return true;
        }
        internal string Confirm(string answer,string trial) {
            if(String.IsNullOrEmpty(trial) || pattern.IsMatch(answer))return null;
            var hits=pattern.Matches(trial);
            if(hits.Count!=1)return null;
            var hit=hits[0];
            var prior=tokens.Matches(answer).Cast<Match>().ToArray();
            var next=tokens.Matches(trial).Cast<Match>().ToArray();
            int pos=Array.FindIndex(next,m=>m.Index==hit.Index);
            if(pos<0 || pos+words.Length>next.Length || next.Length==words.Length)return null;
            string result=null;
            for(int i=0;i<prior.Length;i++) {
                bool sameLeft=Anchors(prior,i-1,next,pos-1,-1);
                // English may omit the introductory article on the second
                // pass. Permit this only at sentence start and retain the
                // original article and every byte following the name.
                bool article=i==1 && pos==0 && Same(prior[0].Value,"the") &&
                    Target.Length>0 && Char.IsLower(Target[0]) && hit.Index==0;
                if(!sameLeft && !article)continue;
                for(int n=words.Length-1;n<=words.Length;n++) {
                    if(!Near(prior,i,n) || !Anchors(prior,i+n,next,pos+words.Length,1))continue;
                    int start=prior[i].Index,end=prior[i+n-1].Index+prior[i+n-1].Length;
                    if(!join.IsMatch(answer.Substring(start,end-start)) ||
                        (start>0 && "-‐‑".Contains(answer[start-1])) ||
                        (end<answer.Length && "-‐‑".Contains(answer[end]))) continue;
                    // Preserve the head's singular or plural form when it
                    // is one of the already aligned words.
                    string last=prior[i+n-1].Value;
                    if(CanAlign(words.Last(),last,words.Length-1,words.Length) &&
                       !Same(last,next[pos+words.Length-1].Value))continue;
                    if(result!=null)return null;
                    string matched=hit.Value;
                    if(article) {
                        if(!String.Equals(answer.Substring(end),trial.Substring(hit.Index+hit.Length),StringComparison.Ordinal))continue;
                        matched=Char.ToLowerInvariant(matched[0])+matched.Substring(1);
                    }
                    result=answer.Substring(0,start)+matched+answer.Substring(end);
                }
            }
            return result;
        }
    }
}
