## Plegado, propagación y eliminación de copia temporal

```sharpc
INI {
    ENT vR = 2 + 3 * 4;
    IMP(vR);
}
```

##  Identidades enteras

```sharpc
INI {
    FUNC ENT fIdentidad(ENT vX) {
        ENT vA = vX + 0;
        ENT vB = vA - 0;
        ENT vC = vB * 1;
        ENT vD = vC / 1;
        ENT vE = 0 + vD;
        ENT vF = 1 * vE;
        REGR vF;
    }
    IMP(fIdentidad(8));
}
```

##  Subexpresión común local

```sharpc
INI {
    FUNC ENT fSuma(ENT vX, ENT vY) {
        ENT vA = vX + vY;
        ENT vB = vX + vY;
        REGR vB;
    }
    IMP(fSuma(2, 3));
}
```


## . Mirilla de condiciones, saltos y código inalcanzable

```sharpc
INI {
    SI(1 < 2) {
        IMP(7);
    }
    SINO {
        IMP(9);
    }
    SI(FALS) {
        IMP(99);
    }
    IMP(8);
}
```

##  Mirilla de funciones intermediarias

```sharpc
INI {
    FUNC ENT fA(ENT vX) {
        REGR fB(vX);
    }
    FUNC ENT fB(ENT vY) {
        REGR fC(vY);
    }
    FUNC ENT fC(ENT vZ) {
        IMP(vZ);
        REGR vZ * 2;
    }
    IMP(fA(5));
}
```

##  Movimiento de un cálculo invariante fuera del bucle

```sharpc
INI {
    FUNC VAC fPrueba(ENT vN, ENT vVueltas) {
        ENT vI = 0;
        MIENT(vI < vVueltas) {
            IMP(vN / 2);
            vI = vI + 1;
        }
    }
    fPrueba(9, 3);
}
```

##   eliminación de una captura temporal

```sharpc
INI {
    ENT vA = 1;
    FUNC ENT fCambiar() {
        vA = 9;
        REGR 2;
    }
    ENT vR = vA + fCambiar();
    IMP(vR);
    IMP(vA);
}
```

##  dentro del bucle

```sharpc
INI {
    FUNC VAC fRiesgo(ENT vN, ENT vD) {
        ENT vI = 0;
        MIENT(vI < vN) {
            IMP(vN / vD);
            vI = vI + 1;
        }
    }
    fRiesgo(0, 0);
}
```
