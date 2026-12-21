section Tokens
  token 0 Number
  token 1 LeftParen
  token 2 RightParen
  token 3 Plus
  token 4 Star

section Names
  rule 0 Start
  rule 1 Expr
  rule 2 Atom
  rule 3 CallSuffix
  op-scope 0 Expr

section TokenSets
  set 0 = [0, 1]
  set 1 = [0, 1]
  set 2 = [1, 2, 3, 4]
  set 3 = [1]

section SplitPolicies
  <none>

section Guards
  pattern-dispatch pattern=0 rule=3
  guard-rule 0
    prod 0 symbols=[NonTerminal:1]
  guard-rule 2
    prod 0 symbols=[Terminal:0]
    prod 1 symbols=[Terminal:1, NonTerminal:1, Terminal:2]
  guard-rule 3
    prod 0 symbols=[Terminal:1, Terminal:2]

section Decisions
  decision-fn rule=2 plan=0
  plan 0 IfChain1 lookahead=Lookahead1 default=-1 coverage=-1 ordered=[0, 1] gates=[]
    entry token=0 -> prod=0
    entry token=1 -> prod=1

section Recovery
  rule=2 follow=2 sync=2 expected=1

section Pratt
  spec rule=1 atom-rule=2
    infix tok=3 prec=10 right=False
    infix tok=4 prec=20 right=False
    virtual-suffix rule=3 prec=30 guard=-1 call=GlobalRule:rule=3:scope=-1

section Units
  function kind=LLRule rule=0 self=GlobalRule:rule=0:scope=-1 decision=none
    begin-node rule=0
    pratt-parse rule=1
    end-node rule=0
    return
  function kind=LLRule rule=2 self=GlobalRule:rule=2:scope=-1 decision=0
    begin-node rule=2
    begin-dispatch plan=0 no-match=[sync:2]
    begin-case-region prod=0
    expect token=0
    case-transfer
    end-case-region
    begin-case-region prod=1
    expect token=1
    pratt-parse rule=1
    expect token=2
    case-transfer
    end-case-region
    end-dispatch
    end-node rule=2
    return
  pratt-unit spec=0
  function kind=LLRule rule=3 self=GlobalRule:rule=3:scope=-1 decision=none
    begin-node rule=3
    expect token=1
    expect token=2
    end-node rule=3
    return
