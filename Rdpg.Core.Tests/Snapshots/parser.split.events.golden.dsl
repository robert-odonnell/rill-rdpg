section Tokens
  token 0 Identifier
  token 1 LessThan
  token 2 GreaterThan
  token 3 RightShift
  token 4 RightShift3
  token 5 LeftParen
  token 6 RightParen

section Names
  rule 0 Start
  rule 1 Expr
  rule 2 Atom
  rule 3 TypeArgs
  rule 4 TypeArgsCall
  op-scope 0 Expr

section TokenSets
  set 0 = [1]
  set 1 = [0]
  set 2 = [5]

section SplitPolicies
  mode 0 angle
  mapping mode=0 composite=3 parts=[2, 2] widths=[1, 1]
  mapping mode=0 composite=4 parts=[2, 2, 2] widths=[1, 1, 1]

section Guards
  plan 0 limit=0 root=3
  node 0 Atom atom=0 children=[]
  node 1 Atom atom=1 children=[]
  node 2 And atom=-1 children=[0, 1]
  node 3 Split atom=-1 children=[2]
  atom 0 Any args=[Token:1]
  atom 1 Try args=[Pattern:1, Token:5]
  pattern-dispatch pattern=1 rule=3
  guard-rule 3
    prod 0 symbols=[Terminal:1, Terminal:0, Terminal:2]

section Decisions

section Recovery

section Pratt
  spec rule=1 atom-rule=2
    virtual-suffix rule=4 prec=95 guard=0 call=OPLocalRule:rule=4:scope=0

section Units
  function kind=LLRule rule=0 self=GlobalRule:rule=0:scope=-1 decision=none
    begin-node rule=0
    pratt-parse rule=1
    end-node rule=0
    return
  pratt-unit spec=0
  function kind=OPLocalRule rule=2 self=OPLocalRule:rule=2:scope=0 decision=none
    begin-node rule=2
    expect token=0
    end-node rule=2
    return
  function kind=OPLocalRule rule=4 self=OPLocalRule:rule=4:scope=0 decision=none
    begin-node rule=4
    call OPLocalRule:rule=3:scope=0
    expect token=5
    expect token=6
    end-node rule=4
    return
  function kind=OPLocalRule rule=3 self=OPLocalRule:rule=3:scope=0 decision=none
    begin-node rule=3
    expect token=1
    expect token=0
    expect token=2
    end-node rule=3
    return
