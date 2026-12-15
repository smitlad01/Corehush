// Copyright (c) 2026 Smit Lad. All rights reserved. Proprietary and confidential. See LICENSE. Unauthorized copying, modification or distribution is prohibited.
using System;
using System.Threading;

class Program {
    static void Main(string[] args) {
        int sec = 60;
        if (args.Length > 0) {
            int s;
            if (int.TryParse(args[0], out s)) {
                sec = s;
            }
        }
        Thread.Sleep(sec * 1000);
    }
}
