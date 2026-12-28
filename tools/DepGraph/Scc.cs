using System;
using System.Collections.Generic;

namespace DepGraph
{
    /// <summary>Strongly connected components (Tarjan, without recursion: the largest cycle here is over a hundred types deep).</summary>
    public static class Scc
    {
        public static List<List<int>> Find(List<int>[] adjacency)
        {
            int n = adjacency.Length, counter = 0;
            var index = new int[n]; var low = new int[n]; var onStack = new bool[n];
            Array.Fill(index, -1);
            var stack = new Stack<int>();
            var result = new List<List<int>>();
            var work = new Stack<(int node, int next)>();

            for (int start = 0; start < n; start++)
            {
                if (index[start] != -1) continue;
                work.Push((start, 0));
                while (work.Count > 0)
                {
                    var (v, next) = work.Pop();
                    if (next == 0) { index[v] = low[v] = counter++; stack.Push(v); onStack[v] = true; }
                    bool descended = false;
                    for (int i = next; i < adjacency[v].Count; i++)
                    {
                        int w = adjacency[v][i];
                        if (index[w] == -1) { work.Push((v, i + 1)); work.Push((w, 0)); descended = true; break; }
                        if (onStack[w]) low[v] = Math.Min(low[v], index[w]);
                    }
                    if (descended) continue;
                    if (low[v] == index[v])
                    {
                        var component = new List<int>();
                        int w;
                        do { w = stack.Pop(); onStack[w] = false; component.Add(w); } while (w != v);
                        result.Add(component);
                    }
                    if (work.Count > 0) { int parent = work.Peek().node; low[parent] = Math.Min(low[parent], low[v]); }
                }
            }
            return result;
        }
    }
}
