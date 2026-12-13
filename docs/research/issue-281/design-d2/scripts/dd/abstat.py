import statistics as s
d = {'main': [8.755, 8.77, 8.776, 8.776, 8.78, 8.756, 8.764, 8.75, 8.775, 8.75],
     'D2': [9.08, 9.083, 9.105, 9.078, 9.101, 9.08, 9.088, 9.057, 9.081, 9.065],
     'b3': [9.067, 9.104, 9.115, 9.053, 9.108, 9.062, 9.105, 9.062, 9.097, 9.046]}
for k, v in d.items(): print(k, 'mean %.3f sd %.3f min %.3f max %.3f over main %+.3f' % (s.mean(v), s.stdev(v), min(v), max(v), s.mean(v) - s.mean(d['main'])))
