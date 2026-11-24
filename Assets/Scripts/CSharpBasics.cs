using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public enum ItemType 
{
    Material,
    Consumable,
    Equipment,
    Quest
}

public class Character
{
    private int hp;
    public int Maxhp { get; private set; }
    public bool Invincible { get; set; }

    public int Hp 
    {
        get { return hp; }
        private set { hp = Mathf.Clamp(value, 0, Maxhp); }

    }


    public string Name { get; }
    public bool isDead => hp <= 0;
    // => 
    // public bool isDead
    // {
    //    get {return hp<=0;}
    // }

    public event Action<int> OnHpChanged;
    public event Action OnDied;
    public event Action<int> OnHealed;

    public Character(string name, int maxHp)
    {
        this.Name = name;
        this.Maxhp = maxHp;
        this.hp = maxHp;
    }


    public void TakeDamage(int amount)
    {
        if (isDead) return;
        if (Invincible) return;
        Hp -= amount;
        OnHpChanged?.Invoke(Hp);// a?.b 的意思是：如果 a 是 null，就跳过，什么都不做；不是 null，才继续执行 .b
        if (isDead) OnDied?.Invoke();
    }

    public void Heal(int amount)
    {
        if (isDead|| amount<=0)  return;
        int beforeHp = Hp;
        Hp += amount;
        int actually = Hp - beforeHp;
        if (actually>0)
        {
            OnHealed?.Invoke(actually);
            OnHpChanged?.Invoke(Hp);  

        }
    }

}


public class  CSharpBasics:MonoBehaviour
{
    private void Start()
    {
        var bag = new List<string> { "苹果", "木棍" };
        bag.Add("石头");
        bag.Remove("苹果");
        Debug.Log($"背包里有{bag.Count}个物品,第一个是{bag[0]} ");
        foreach (var item in bag) Debug.Log(item);

        var counts = new Dictionary<string, int>();
        counts["苹果"] = 3;

        if (counts.TryGetValue("香蕉", out int banana))
            Debug.Log($"香蕉{banana}个");
        else
            Debug.Log("没有香蕉");

        var npc = new Character("村长", 50);
        npc.OnHpChanged += hp => Debug.Log($"{npc.Name}剩余血量{hp}");
        npc.OnDied += () => Debug.Log($"{npc.Name}死了");
        npc.OnHealed += healhp =>Debug.Log($"{npc.Name}恢复血量{healhp}");

        npc.TakeDamage(20);
        npc.Heal(100);
        npc.TakeDamage(100);

       




        ItemType type = ItemType.Consumable;
        switch (type)
        {
            case ItemType.Consumable: Debug.Log("可以吃"); break;
            case ItemType.Quest: Debug.Log("任务物品，不能丢"); break;
            default: Debug.Log("其他物品"); break;
        }


        var items = new Dictionary<string, int>
        {
            ["苹果"] = 3,
            ["木棍"] = 5,
            ["石头"] = 0,
        };

        int total = 0;
        foreach (var (name, count) in items)
        {
            if (count == 0) continue;
            total += count;
            Debug.Log($"{name}有{count}个");
        }
        Debug.Log($"总共有{total}个物品");

        List<string> names = new List<string>();
        foreach (var (n,c) in items)
        {
            if (c > 0) names.Add(n);
        }
        
    }
}



