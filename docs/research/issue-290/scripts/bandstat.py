import sys, numpy as np
S = sys.argv[1]
for r in (26, 51, 64):
    b0 = np.loadtxt(f'{S}/d/bd0/r{r}/band.txt'); b1 = np.loadtxt(f'{S}/d/bd1/r{r}/band.txt')
    L = b0[:, 1:] @ [0.2126, 0.7152, 0.0722]; m = L.mean()
    x = L - m; ac = [np.dot(x[:-k], x[k:]) / np.dot(x, x) for k in range(1, 9)]
    F = np.abs(np.fft.rfft(x)) ** 2; fr = np.fft.rfftfreq(len(x)); top = np.argsort(F)[::-1][:4]
    w8 = np.convolve(L, np.ones(8) / 8, 'valid') / m; w32 = np.convolve(L, np.ones(32) / 32, 'valid') / m
    print(f'r{r}: mean {m:.4f} sd/mean {L.std()/m:.2f}; autocorr lag1..8 ' + ' '.join('%.2f' % a for a in ac))
    print(f'   strongest periods (frames): ' + ', '.join('%.1f (%.0f%%)' % (1 / fr[i], 100 * F[i] / F[1:].sum()) for i in top if fr[i] > 0))
    print(f'   8-frame window mean / mean: min {w8.min():.2f} p10 {np.percentile(w8,10):.2f} p90 {np.percentile(w8,90):.2f} max {w8.max():.2f}; 32-frame: min {w32.min():.2f} max {w32.max():.2f}')
    print(f'   frames 0..7 window {L[:8].mean()/m:.2f}; sd of 8-frame means / (sd/sqrt 8) = {w8[::8].std()*m/(L.std()/np.sqrt(8)):.2f}')
    src = b1[:, 1:4]; print('   per source mean (own, near4, foot) ' + ' '.join('%.4f' % v for v in src.mean(0)) + '; sd ' + ' '.join('%.4f' % v for v in src.std(0)) + '; lag-1 autocorr ' + ' '.join('%.2f' % (np.corrcoef(src[:-1, c], src[1:, c])[0, 1]) for c in range(3)))
