;;; Scenario: PIPEBREAK2S -- convert an existing gap (made by PIPEBREAK) into S marks.
;;;
;;; Pre:  PIPEBREAK width 100, gap mode, vertical -> P2 (x=800) becomes
;;;       [-200,-150] and [-50,200]; pipe ends are (800,-150) and (800,-50).
;;; Main: PIPEBREAK2S width 100 -> it must find that gap geometrically and add
;;;       ONE 5-fit-point SPLINE per pipe end, shaped exactly like PIPEBREAK's S mode:
;;;         mark at (800,-150): (850,-150)(825,-162.5)(800,-150)(775,-137.5)(750,-150)
;;;         mark at (800,-50) : (850,-50)(825,-62.5)(800,-50)(775,-37.5)(750,-50)
;;;       The pipe itself stays cut (conversion adds marks, it does not re-join).
;;; Idempotency: running the command twice must still leave exactly 2 splines.

(defun cfp-pt-eq (p q tol)
  (and (cf-approx (car p) (car q) tol) (cf-approx (cadr p) (cadr q) tol))
)

(defun cfp-list-eq (a b tol)
  (if (/= (length a) (length b))
    nil
    (apply 'and (mapcar '(lambda (p q) (cfp-pt-eq p q tol)) a b))
  )
)

(defun cf-spline-fits (lay / ss i e out pts)
  (setq out '())
  (setq ss (ssget "X" (list (cons 0 "SPLINE") (cons 8 lay))))
  (if ss
    (progn
      (setq i 0)
      (while (< i (sslength ss))
        (setq e (entget (ssname ss i)))
        (setq pts '())
        (foreach x e
          (if (= (car x) 11)
            (setq pts (cons (list (car (cdr x)) (cadr (cdr x))) pts))
          )
        )
        (setq out (cons (reverse pts) out))
        (setq i (1+ i))
      )
    )
  )
  out
)

(defun cfp-count-penta (lst penta / n)
  (setq n 0)
  (foreach s lst
    (if (cfp-list-eq s penta 0.000001) (setq n (1+ n)))
  )
  n
)

(defun cfp-penta-present (lst penta)
  (= (cfp-count-penta lst penta) 1)
)

(cf-report "pipebreak2s/pipe-line-count"
           (= (cf-line-count "PIPE") 4)
           (strcat "expected 4 (P1 + 2 P2 pieces + P3), actual " (itoa (cf-line-count "PIPE"))))

(setq cf-v2 (cf-vsegs "PIPE" 800.0 0.000001))
(cf-report "pipebreak2s/P2-gap-intervals"
           (cf-seqs-equal cf-v2 '((-200.0 -150.0) (-50.0 200.0)) 0.000001)
           (strcat "expected [-200,-150][-50,200], actual " (cf-fmt-seqs cf-v2)))

(setq cf-s (cf-spline-fits "PIPE"))
(cf-report "pipebreak2s/spline-count"
           (= (length cf-s) 2)
           (strcat "expected 2 SPLINE on PIPE (one per pipe end), actual " (itoa (length cf-s))))

(cf-report "pipebreak2s/spline-fit-count"
           (and (= (length cf-s) 2)
                (apply 'and (mapcar '(lambda (p) (= (length p) 5)) cf-s)))
           (strcat "expected 5 fit points each, actual " (vl-princ-to-string (mapcar 'length cf-s))))

(cf-report "pipebreak2s/mark-at-800-150"
           (and (= (length cf-s) 2)
                (cfp-penta-present cf-s '((850.0 -150.0) (825.0 -162.5) (800.0 -150.0) (775.0 -137.5) (750.0 -150.0))))
           (strcat "expected mark around (800,-150), actual " (vl-princ-to-string cf-s)))

(cf-report "pipebreak2s/mark-at-800-50"
           (and (= (length cf-s) 2)
                (cfp-penta-present cf-s '((850.0 -50.0) (825.0 -62.5) (800.0 -50.0) (775.0 -37.5) (750.0 -50.0))))
           (strcat "expected mark around (800,-50), actual " (vl-princ-to-string cf-s)))

(cf-report "pipebreak2s/inst-layer-untouched"
           (= (cf-line-count "INST") 2)
           (strcat "expected 2, actual " (itoa (cf-line-count "INST"))))

(cf-report "pipebreak2s/other-layer-untouched"
           (= (cf-line-count "OTHER") 1)
           (strcat "expected 1, actual " (itoa (cf-line-count "OTHER"))))

(cf-finish)
